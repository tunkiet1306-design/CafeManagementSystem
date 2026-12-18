using FaceAiSharp;
using Microsoft.ML.OnnxRuntime;
using OnnxSessionOptions = Microsoft.ML.OnnxRuntime.SessionOptions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace CafeServer.Services
{
    public sealed record FaceExtractionResult(
        bool Success,
        float[]? Embedding,
        byte[]? EmbeddingBytes,
        float DetectionConfidence,
        string? CroppedPortraitBase64,
        string? ErrorMessage)
    {
        public static FaceExtractionResult Fail(string message)
            => new(false, null, null, 0f, null, message);

        public static FaceExtractionResult Ok(
            float[] embedding,
            byte[] embeddingBytes,
            float confidence,
            string croppedPortraitBase64)
            => new(true, embedding, embeddingBytes, confidence, croppedPortraitBase64, null);
    }

    public sealed record ProfileMatchResult(
        float FinalScore,
        float MaxSampleScore,
        float CentroidScore,
        int SampleCount);

    /// <summary>
    /// Dịch vụ xác thực danh tính khuôn mặt AI thế hệ 2 (SCRFD 2.5G KPS + ArcFace LResNet100E-IR INT8):
    /// - Phát hiện đa tầng: tự động xoay EXIF, khôi phục ảnh thiếu sáng/ngược sáng và ảnh nghiêng ±18°.
    /// - Trích xuất Dual-View TTA: kết hợp ảnh gốc + lật gương (hủy bất đối xứng webcam/điện thoại) và
    ///   bản chuẩn hóa màu sắc/ánh sáng thích ứng (Gray-World White Balance + Adaptive Gamma + Contrast),
    ///   giúp nhận diện bền vững qua nhiều góc chụp, màu đèn quán và bối cảnh khác nhau.
    /// - Hỗ trợ hồ sơ đa góc (1-5 mẫu đã xác minh cùng 1 người) + đối chiếu kết hợp Max-Sample & Centroid.
    /// - Tự động cắt ảnh chân dung sạch nền làm ảnh mẫu lưu hồ sơ.
    /// </summary>
    public sealed class FaceRecognitionService : IDisposable
    {
        public const string CurrentModelVersion = "ArcFace-LResNet100E-IR-int8-v2-DualWB";
        public const int EmbeddingLength = 512;
        public const int MaxSamplesPerStaff = 5;
        public const int MaxBase64PhotoLength = 900_000; // ~675KB JPEG/PNG (đủ nét cho ảnh tải lên từ điện thoại)

        private const int MaxInferenceDimension = 1280;
        private const int MinImageDimension = 80;
        private const int MaxImageDimension = 6000;
        private const float MinFacePixelSize = 48f;
        private const float MinSecondaryFacePixelSize = 30f;
        private const double MinSharpnessLaplacianVar = 1.5;

        private readonly SemaphoreSlim _inferenceLock = new(1, 1);
        private OnnxSessionOptions? _detectorSessionOptions;
        private OnnxSessionOptions? _embedderSessionOptions;
        private IFaceDetectorWithLandmarks? _detector;
        private IFaceEmbeddingsGenerator? _embedder;
        private bool _disposed;

        public float MatchThreshold { get; }
        public float DuplicateAccountThreshold { get; }
        public float SamePersonEnrollThreshold { get; }
        public float MinDetectionConfidence { get; }
        public float MultiFaceDetectionConfidence { get; }
        public float MinFaceSizeRatio { get; }

        public FaceRecognitionService(IConfiguration configuration)
        {
            var section = configuration.GetSection("FaceVerificationSettings");
            MatchThreshold = Math.Clamp(section.GetValue("MatchThreshold", 0.48f), 0.35f, 0.85f);
            DuplicateAccountThreshold = Math.Clamp(section.GetValue("DuplicateAccountThreshold", 0.50f), 0.38f, 0.85f);
            SamePersonEnrollThreshold = Math.Clamp(section.GetValue("SamePersonEnrollThreshold", 0.42f), 0.32f, 0.80f);
            MinDetectionConfidence = Math.Clamp(section.GetValue("MinDetectionConfidence", 0.65f), 0.45f, 0.95f);
            MultiFaceDetectionConfidence = Math.Clamp(section.GetValue("MultiFaceDetectionConfidence", 0.55f), 0.40f, 0.90f);
            MinFaceSizeRatio = Math.Clamp(section.GetValue("MinFaceSizeRatio", 0.05f), 0.03f, 0.40f);
        }

        public static bool ValidatePhotoBase64(
            string? rawBase64,
            out string normalizedBase64,
            out byte[] photoBytes,
            out string? errorMessage)
        {
            normalizedBase64 = string.Empty;
            photoBytes = Array.Empty<byte>();

            if (string.IsNullOrWhiteSpace(rawBase64))
            {
                errorMessage = "Vui lòng chụp hoặc tải ảnh khuôn mặt hợp lệ trước khi xác nhận.";
                return false;
            }

            string cleaned = rawBase64.Trim();
            if (cleaned.Length > MaxBase64PhotoLength)
            {
                errorMessage = "Ảnh khuôn mặt vượt quá dung lượng cho phép.";
                return false;
            }

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(cleaned);
            }
            catch (FormatException)
            {
                errorMessage = "Dữ liệu ảnh Base64 không hợp lệ.";
                return false;
            }

            if (bytes.Length < 8)
            {
                errorMessage = "Ảnh khuôn mặt không hợp lệ.";
                return false;
            }

            bool isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
            bool isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
            if (!isJpeg && !isPng)
            {
                errorMessage = "Ảnh khuôn mặt phải là định dạng JPEG hoặc PNG hợp lệ.";
                return false;
            }

            normalizedBase64 = cleaned;
            photoBytes = bytes;
            errorMessage = null;
            return true;
        }

        public static bool ValidatePhotoSource(string? rawSource, out bool isUpload, out string? errorMessage)
        {
            string source = string.IsNullOrWhiteSpace(rawSource) ? "Webcam" : rawSource.Trim();
            if (source.Equals("Webcam", StringComparison.OrdinalIgnoreCase))
            {
                isUpload = false;
                errorMessage = null;
                return true;
            }

            if (source.Equals("Upload", StringComparison.OrdinalIgnoreCase))
            {
                isUpload = true;
                errorMessage = null;
                return true;
            }

            isUpload = false;
            errorMessage = "Nguồn ảnh không hợp lệ (chỉ hỗ trợ Webcam hoặc Upload).";
            return false;
        }

        private void EnsureModelsLoaded()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_detector != null && _embedder != null) return;

            int intraThreads = Math.Clamp(Environment.ProcessorCount, 1, 2);

            _detectorSessionOptions = new OnnxSessionOptions
            {
                IntraOpNumThreads = intraThreads,
                InterOpNumThreads = 1,
                EnableCpuMemArena = false,
                EnableMemoryPattern = false,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
            };
            _embedderSessionOptions = new OnnxSessionOptions
            {
                IntraOpNumThreads = intraThreads,
                InterOpNumThreads = 1,
                EnableCpuMemArena = false,
                EnableMemoryPattern = false,
                ExecutionMode = ExecutionMode.ORT_SEQUENTIAL
            };

            _detector = FaceAiSharpBundleFactory.CreateFaceDetectorWithLandmarks(_detectorSessionOptions);
            _embedder = FaceAiSharpBundleFactory.CreateFaceEmbeddingsGenerator(_embedderSessionOptions);
            Console.WriteLine($"[FACE-AI] Đã khởi tạo SCRFD + {CurrentModelVersion} (Match>={MatchThreshold:F2}, Dup>={DuplicateAccountThreshold:F2}, SamePerson>={SamePersonEnrollThreshold:F2}).");
        }

        /// <summary>
        /// Phân tích ảnh chụp hoặc ảnh tải lên:
        /// - Tự động chuẩn hướng EXIF, hỗ trợ khôi phục ảnh tối/nghiêng.
        /// - Đảm bảo chỉ lấy duy nhất 1 khuôn mặt rõ nét (webcam chặn tuyệt đối >= 2 người; ảnh tải lên chặn ảnh tập thể).
        /// - Trích xuất vector Dual-View TTA (512 chiều chuẩn hóa L2) và cắt ảnh chân dung sạch nền.
        /// </summary>
        public async Task<FaceExtractionResult> ExtractSingleFaceAsync(
            byte[] imageBytes,
            bool isUploadPhoto = false,
            CancellationToken ct = default)
        {
            if (imageBytes == null || imageBytes.Length < 8)
                return FaceExtractionResult.Fail("Dữ liệu ảnh không hợp lệ.");

            Image<Rgb24>? baseImg = null;
            try
            {
                baseImg = Image.Load<Rgb24>(imageBytes);
            }
            catch
            {
                return FaceExtractionResult.Fail("Không thể giải mã ảnh khuôn mặt. Vui lòng dùng ảnh JPEG hoặc PNG hợp lệ.");
            }

            try
            {
                baseImg.Mutate(x => x.AutoOrient());

                if (baseImg.Width < MinImageDimension || baseImg.Height < MinImageDimension)
                    return FaceExtractionResult.Fail("Độ phân giải ảnh quá nhỏ để xác thực khuôn mặt. Vui lòng chụp lại.");

                if (baseImg.Width > MaxImageDimension || baseImg.Height > MaxImageDimension)
                    return FaceExtractionResult.Fail("Kích thước ảnh vượt quá giới hạn xử lý cho phép.");

                int maxSide = Math.Max(baseImg.Width, baseImg.Height);
                if (maxSide > MaxInferenceDimension)
                {
                    double scale = MaxInferenceDimension / (double)maxSide;
                    int newW = Math.Max(1, (int)Math.Round(baseImg.Width * scale));
                    int newH = Math.Max(1, (int)Math.Round(baseImg.Height * scale));
                    baseImg.Mutate(x => x.Resize(newW, newH));
                }

                await _inferenceLock.WaitAsync(ct);
                try
                {
                    EnsureModelsLoaded();

                    Image<Rgb24> workingImg = baseImg;
                    Image<Rgb24>? ownedRotatedImg = null;
                    try
                    {
                        var candidateFaces = DetectCandidateFaces(workingImg);

                        // Khôi phục 1: Ảnh quá tối hoặc ngược sáng -> tăng sáng/tương phản tạm để SCRFD tìm mốc trên cùng tọa độ
                        if (candidateFaces.Count == 0)
                        {
                            using var boosted = workingImg.Clone(ctx => ctx.Brightness(1.38f).Contrast(1.25f));
                            candidateFaces = DetectCandidateFaces(boosted);
                        }

                        // Khôi phục 2: Ảnh chụp nghiêng đầu ±18° (thường gặp khi chụp điện thoại)
                        if (candidateFaces.Count == 0)
                        {
                            foreach (float angle in new[] { 18f, -18f })
                            {
                                var rotated = baseImg.Clone(ctx => ctx.Rotate(angle));
                                var rotFaces = DetectCandidateFaces(rotated);
                                if (rotFaces.Count > 0)
                                {
                                    ownedRotatedImg = rotated;
                                    workingImg = rotated;
                                    candidateFaces = rotFaces;
                                    break;
                                }
                                rotated.Dispose();
                            }
                        }

                        if (candidateFaces.Count == 0)
                        {
                            return FaceExtractionResult.Fail(
                                "Không phát hiện khuôn mặt người rõ ràng trong ảnh. Vui lòng nhìn thẳng vào camera ở nơi đủ sáng và không che khuất khuôn mặt.");
                        }

                        FaceDetectorResult face;
                        if (candidateFaces.Count > 1)
                        {
                            if (!isUploadPhoto)
                            {
                                return FaceExtractionResult.Fail(
                                    $"Phát hiện {candidateFaces.Count} khuôn mặt trong khung hình. Vui lòng chỉ có duy nhất 1 người (chính chủ tài khoản) khi xác thực.");
                            }

                            // Với ảnh tải lên từ máy của Quản lý: vẫn chặn ảnh tập thể có nhiều người ngang cỡ,
                            // nhưng bỏ qua người qua đường rất nhỏ ở nền xa (< 20% diện tích khuôn mặt chính).
                            float primaryArea = candidateFaces[0].Box.Width * candidateFaces[0].Box.Height;
                            int prominentCount = candidateFaces.Count(f => (f.Box.Width * f.Box.Height) >= primaryArea * 0.20f);
                            if (prominentCount > 1)
                            {
                                return FaceExtractionResult.Fail(
                                    $"Ảnh tải lên có {prominentCount} người đứng nổi bật trong khung hình. Vui lòng chọn ảnh chân dung cá nhân của nhân viên (hoặc cắt gọn chỉ giữ khuôn mặt nhân viên).");
                            }

                            face = candidateFaces[0];
                        }
                        else
                        {
                            face = candidateFaces[0];
                        }

                        float confidence = face.Confidence ?? 0f;
                        float requiredConf = isUploadPhoto ? Math.Min(MinDetectionConfidence, 0.58f) : MinDetectionConfidence;
                        if (confidence < requiredConf)
                        {
                            return FaceExtractionResult.Fail(
                                "Khuôn mặt chưa đủ rõ nét để xác thực danh tính. Vui lòng giữ thẳng mặt, đủ sáng và chụp lại.");
                        }

                        if (face.Landmarks == null || face.Landmarks.Count < 5)
                        {
                            return FaceExtractionResult.Fail(
                                "Không nhận diện đủ các điểm đặc trưng khuôn mặt (mắt, mũi, miệng). Vui lòng nhìn thẳng hơn vào ống kính.");
                        }

                        float minRatio = isUploadPhoto ? MinFaceSizeRatio : Math.Max(MinFaceSizeRatio, 0.08f);
                        float maxSizeRatio = Math.Max(face.Box.Width / workingImg.Width, face.Box.Height / workingImg.Height);
                        if (face.Box.Width < MinFacePixelSize || face.Box.Height < MinFacePixelSize || maxSizeRatio < minRatio)
                        {
                            return FaceExtractionResult.Fail(
                                "Khuôn mặt quá nhỏ hoặc quá xa ống kính. Vui lòng đưa mặt lại gần chính giữa khung oval (hoặc chọn ảnh chân dung rõ mặt hơn).");
                        }

                        foreach (var pt in face.Landmarks)
                        {
                            if (pt.X < -6f || pt.X > workingImg.Width + 6f || pt.Y < -6f || pt.Y > workingImg.Height + 6f)
                            {
                                return FaceExtractionResult.Fail(
                                    "Khuôn mặt bị lệch hoặc cắt mép khung hình. Vui lòng căn chỉnh toàn bộ khuôn mặt nằm trong khung.");
                            }
                        }

                        // Cắt ảnh chân dung sạch nền để lưu ảnh đại diện hồ sơ
                        string portraitBase64 = BuildCleanPortraitBase64(workingImg, face.Box);

                        // Căn chỉnh chuẩn 5 điểm mốc (loại bỏ hoàn toàn nền và góc nghiêng đầu)
                        using var aligned = workingImg.Clone();
                        _embedder!.AlignFaceUsingLandmarks(aligned, face.Landmarks);

                        // Chuẩn hóa ánh sáng/màu sắc rồi mới kiểm tra độ mờ cực đoan (tránh lọc nhầm ảnh thiếu sáng / webcam độ phân giải vừa)
                        using var normImg = ApplyPhotometricNormalization(aligned);
                        double sharpness = ComputeLaplacianVariance(normImg);
                        if (sharpness < MinSharpnessLaplacianVar)
                        {
                            return FaceExtractionResult.Fail(
                                "Ảnh khuôn mặt bị mờ nhòe hoàn toàn hoặc bị che ống kính. Vui lòng giữ yên camera và chụp lại.");
                        }

                        // Trích xuất vector Dual-View TTA (Raw TTA 60% + Photometric Normalized TTA 40%)
                        float[]? embedding = GenerateDualViewTtaEmbedding(aligned, normImg);
                        if (embedding == null)
                        {
                            return FaceExtractionResult.Fail(
                                "Không trích xuất được đặc trưng khuôn mặt hợp lệ. Vui lòng chụp lại ở điều kiện ánh sáng tốt hơn.");
                        }

                        byte[] bytes = SerializeEmbedding(embedding);
                        return FaceExtractionResult.Ok(embedding, bytes, confidence, portraitBase64);
                    }
                    finally
                    {
                        ownedRotatedImg?.Dispose();
                    }
                }
                finally
                {
                    _inferenceLock.Release();
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[FACE-AI ERROR] Lỗi xử lý nhận diện khuôn mặt: {ex.Message}");
                return FaceExtractionResult.Fail("Hệ thống nhận diện khuôn mặt tạm thời không xử lý được ảnh này. Vui lòng chụp lại.");
            }
            finally
            {
                baseImg.Dispose();
            }
        }

        private List<FaceDetectorResult> DetectCandidateFaces(Image<Rgb24> img)
        {
            return _detector!.DetectFaces(img)
                .Where(f => (f.Confidence ?? 0f) >= MultiFaceDetectionConfidence
                         && f.Box.Width >= MinSecondaryFacePixelSize
                         && f.Box.Height >= MinSecondaryFacePixelSize)
                .OrderByDescending(f => f.Box.Width * f.Box.Height)
                .ToList();
        }

        private float[]? GenerateDualViewTtaEmbedding(Image<Rgb24> aligned, Image<Rgb24> normImg)
        {
            // View 1: Ảnh căn chỉnh tự nhiên + bản lật gương ngang (TTA)
            float[] eRaw = _embedder!.GenerateEmbedding(aligned);
            if (!TryNormalizeL2(eRaw)) return null;

            float[] eFlip;
            using (var flipped = aligned.Clone(ctx => ctx.Flip(FlipMode.Horizontal)))
            {
                eFlip = _embedder.GenerateEmbedding(flipped);
            }
            if (!TryNormalizeL2(eFlip)) return null;

            float[] eTta = BlendAndNormalize(eRaw, 0.5f, eFlip, 0.5f);

            // View 2: Ảnh căn chỉnh đã chuẩn hóa cân bằng trắng (Gray-World) + Gamma/Contrast thích ứng + TTA
            float[] eNorm = _embedder.GenerateEmbedding(normImg);
            if (!TryNormalizeL2(eNorm)) return eTta;

            float[] eNormFlip;
            using (var normFlipped = normImg.Clone(ctx => ctx.Flip(FlipMode.Horizontal)))
            {
                eNormFlip = _embedder.GenerateEmbedding(normFlipped);
            }
            if (!TryNormalizeL2(eNormFlip)) return eTta;

            float[] eNormTta = BlendAndNormalize(eNorm, 0.5f, eNormFlip, 0.5f);

            // Kết hợp 60% đặc trưng tự nhiên + 40% đặc trưng bất biến màu sắc/ánh sáng
            return BlendAndNormalize(eTta, 0.60f, eNormTta, 0.40f);
        }

        /// <summary>
        /// Chuẩn hóa màu sắc & độ sáng trên vùng trung tâm 70% khuôn mặt đã căn chỉnh:
        /// - Khử ám màu vàng đèn quán / xanh đèn huỳnh quang bằng Gray-World có giới hạn biên độ [0.78, 1.32].
        /// - Tự động điều chỉnh Gamma nếu mặt quá tối (ca đêm / ngược sáng) hoặc quá chói.
        /// - Tăng nhẹ độ tương phản nếu ảnh mờ sương (low contrast).
        /// </summary>
        private static Image<Rgb24> ApplyPhotometricNormalization(Image<Rgb24> aligned)
        {
            var copy = aligned.Clone();
            int w = copy.Width;
            int h = copy.Height;
            int x0 = (int)(w * 0.15);
            int x1 = Math.Max(x0 + 1, (int)(w * 0.85));
            int y0 = (int)(h * 0.15);
            int y1 = Math.Max(y0 + 1, (int)(h * 0.85));

            double sumR = 0, sumG = 0, sumB = 0, sumY = 0, sumY2 = 0;
            int count = 0;
            copy.ProcessPixelRows(acc =>
            {
                for (int y = y0; y < y1; y++)
                {
                    var row = acc.GetRowSpan(y);
                    for (int x = x0; x < x1; x++)
                    {
                        var p = row[x];
                        sumR += p.R;
                        sumG += p.G;
                        sumB += p.B;
                        double lum = 0.299 * p.R + 0.587 * p.G + 0.114 * p.B;
                        sumY += lum;
                        sumY2 += lum * lum;
                        count++;
                    }
                }
            });

            if (count == 0) return copy;

            double meanR = Math.Max(1.0, sumR / count);
            double meanG = Math.Max(1.0, sumG / count);
            double meanB = Math.Max(1.0, sumB / count);
            double grayAvg = (meanR + meanG + meanB) / 3.0;

            double gR = Math.Clamp(1.0 + 0.60 * ((grayAvg / meanR) - 1.0), 0.78, 1.32);
            double gG = Math.Clamp(1.0 + 0.60 * ((grayAvg / meanG) - 1.0), 0.78, 1.32);
            double gB = Math.Clamp(1.0 + 0.60 * ((grayAvg / meanB) - 1.0), 0.78, 1.32);

            double meanY = sumY / count;
            double stdY = Math.Sqrt(Math.Max(1.0, (sumY2 / count) - (meanY * meanY)));

            double gamma = 1.0;
            if (meanY < 100.0 && meanY > 5.0)
                gamma = Math.Clamp(Math.Log(125.0 / 255.0) / Math.Log(meanY / 255.0), 0.45, 1.0);
            else if (meanY > 175.0 && meanY < 250.0)
                gamma = Math.Clamp(Math.Log(140.0 / 255.0) / Math.Log(meanY / 255.0), 1.0, 2.0);

            double contrastGain = stdY < 32.0 ? Math.Clamp(38.0 / Math.Max(stdY, 10.0), 1.0, 1.45) : 1.0;

            copy.ProcessPixelRows(acc =>
            {
                for (int y = 0; y < h; y++)
                {
                    var row = acc.GetRowSpan(y);
                    for (int x = 0; x < w; x++)
                    {
                        var p = row[x];
                        double r = Math.Clamp(p.R * gR, 0.0, 255.0);
                        double g = Math.Clamp(p.G * gG, 0.0, 255.0);
                        double b = Math.Clamp(p.B * gB, 0.0, 255.0);

                        if (Math.Abs(gamma - 1.0) > 0.02)
                        {
                            r = Math.Pow(r / 255.0, gamma) * 255.0;
                            g = Math.Pow(g / 255.0, gamma) * 255.0;
                            b = Math.Pow(b / 255.0, gamma) * 255.0;
                        }

                        if (contrastGain > 1.02)
                        {
                            r = (r - 128.0) * contrastGain + 128.0;
                            g = (g - 128.0) * contrastGain + 128.0;
                            b = (b - 128.0) * contrastGain + 128.0;
                        }

                        row[x] = new Rgb24(
                            (byte)Math.Clamp(Math.Round(r), 0, 255),
                            (byte)Math.Clamp(Math.Round(g), 0, 255),
                            (byte)Math.Clamp(Math.Round(b), 0, 255));
                    }
                }
            });

            return copy;
        }

        private static double ComputeLaplacianVariance(Image<Rgb24> img)
        {
            int w = img.Width;
            int h = img.Height;
            if (w < 8 || h < 8) return 100.0;

            double[,] gray = new double[h, w];
            img.ProcessPixelRows(acc =>
            {
                for (int y = 0; y < h; y++)
                {
                    var row = acc.GetRowSpan(y);
                    for (int x = 0; x < w; x++)
                    {
                        var p = row[x];
                        gray[y, x] = 0.299 * p.R + 0.587 * p.G + 0.114 * p.B;
                    }
                }
            });

            double sum = 0.0, sumSq = 0.0;
            int count = 0;
            for (int y = 1; y < h - 1; y++)
            {
                for (int x = 1; x < w - 1; x++)
                {
                    double lap = gray[y - 1, x] + gray[y + 1, x] + gray[y, x - 1] + gray[y, x + 1] - (4.0 * gray[y, x]);
                    sum += lap;
                    sumSq += lap * lap;
                    count++;
                }
            }

            if (count == 0) return 100.0;
            double mean = sum / count;
            return Math.Max(0.0, (sumSq / count) - (mean * mean));
        }

        private static string BuildCleanPortraitBase64(Image<Rgb24> img, RectangleF box)
        {
            float cx = box.X + (box.Width * 0.5f);
            float cy = box.Y + (box.Height * 0.45f);
            float side = Math.Max(box.Width * 2.0f, box.Height * 1.95f);

            int cropX = Math.Clamp((int)Math.Floor(cx - side * 0.5f), 0, Math.Max(0, img.Width - 1));
            int cropY = Math.Clamp((int)Math.Floor(cy - side * 0.5f), 0, Math.Max(0, img.Height - 1));
            int cropW = Math.Clamp((int)Math.Ceiling(side), 1, img.Width - cropX);
            int cropH = Math.Clamp((int)Math.Ceiling(side), 1, img.Height - cropY);

            using var portrait = img.Clone(ctx =>
            {
                ctx.Crop(new Rectangle(cropX, cropY, cropW, cropH));
                int maxDim = Math.Max(cropW, cropH);
                if (maxDim > 360)
                {
                    double scale = 360.0 / maxDim;
                    ctx.Resize(Math.Max(1, (int)Math.Round(cropW * scale)), Math.Max(1, (int)Math.Round(cropH * scale)));
                }
            });

            using var ms = new MemoryStream();
            portrait.SaveAsJpeg(ms, new JpegEncoder { Quality = 86 });
            return Convert.ToBase64String(ms.ToArray());
        }

        private static float[] BlendAndNormalize(float[] a, float wa, float[] b, float wb)
        {
            float[] result = new float[EmbeddingLength];
            for (int i = 0; i < EmbeddingLength; i++)
                result[i] = (a[i] * wa) + (b[i] * wb);
            TryNormalizeL2(result);
            return result;
        }

        public static float[]? ComputePrototypeCentroid(IEnumerable<float[]> embeddings)
        {
            double[] acc = new double[EmbeddingLength];
            int count = 0;
            foreach (var emb in embeddings)
            {
                if (emb == null || emb.Length != EmbeddingLength) continue;
                for (int i = 0; i < EmbeddingLength; i++)
                    acc[i] += emb[i];
                count++;
            }

            if (count == 0) return null;

            float[] centroid = new float[EmbeddingLength];
            for (int i = 0; i < EmbeddingLength; i++)
                centroid[i] = (float)(acc[i] / count);

            return TryNormalizeL2(centroid) ? centroid : null;
        }

        /// <summary>
        /// Đánh giá độ khớp của ảnh chụp với toàn bộ hồ sơ đa góc (1-5 ảnh mẫu + vector trung tâm) của 1 nhân viên.
        /// </summary>
        public static ProfileMatchResult EvaluateProfileMatch(
            ReadOnlySpan<float> probeEmbedding,
            IReadOnlyList<float[]> staffSamples,
            float[]? staffCentroid = null)
        {
            float maxSample = -1f;
            int validSamples = 0;

            foreach (var sample in staffSamples)
            {
                if (sample == null || sample.Length != EmbeddingLength) continue;
                float sim = ComputeCosineSimilarity(probeEmbedding, sample);
                if (sim > maxSample) maxSample = sim;
                validSamples++;
            }

            float[]? effectiveCentroid = staffCentroid ?? (validSamples > 0 ? ComputePrototypeCentroid(staffSamples) : null);
            float centroidSim = effectiveCentroid != null
                ? ComputeCosineSimilarity(probeEmbedding, effectiveCentroid)
                : -1f;

            if (validSamples == 0)
                return new ProfileMatchResult(centroidSim, centroidSim, centroidSim, effectiveCentroid != null ? 1 : 0);

            if (validSamples == 1)
            {
                float score = Math.Max(maxSample, centroidSim);
                return new ProfileMatchResult(score, maxSample, centroidSim, 1);
            }

            // Kết hợp góc khớp nhất (70%) và trung tâm danh tính đa góc (30%), không thấp hơn điểm trung tâm
            float blended = (0.70f * maxSample) + (0.30f * centroidSim);
            float finalScore = Math.Max(centroidSim, blended);
            return new ProfileMatchResult(finalScore, maxSample, centroidSim, validSamples);
        }

        public static bool TryNormalizeL2(float[] vector)
        {
            if (vector == null || vector.Length != EmbeddingLength)
                return false;

            double sumSq = 0.0;
            for (int i = 0; i < vector.Length; i++)
            {
                float v = vector[i];
                if (float.IsNaN(v) || float.IsInfinity(v))
                    return false;
                sumSq += v * (double)v;
            }

            if (sumSq <= 1e-12)
                return false;

            float invNorm = (float)(1.0 / Math.Sqrt(sumSq));
            for (int i = 0; i < vector.Length; i++)
                vector[i] *= invNorm;

            return true;
        }

        public static float ComputeCosineSimilarity(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
        {
            if (a.Length != EmbeddingLength || b.Length != EmbeddingLength)
                return -1f;

            double dot = 0.0;
            double normA = 0.0;
            double normB = 0.0;
            for (int i = 0; i < EmbeddingLength; i++)
            {
                double av = a[i];
                double bv = b[i];
                dot += av * bv;
                normA += av * av;
                normB += bv * bv;
            }

            if (normA <= 1e-12 || normB <= 1e-12)
                return -1f;

            double sim = dot / Math.Sqrt(normA * normB);
            return (float)Math.Clamp(sim, -1.0, 1.0);
        }

        public static int ToSimilarityPercent(float similarity)
            => Math.Clamp((int)Math.Round(similarity * 100f), 0, 100);

        /// <summary>
        /// Kiểm tra xem khuôn mặt mới có trùng với bất kỳ tài khoản nhân viên khác nào đã đăng ký hay không
        /// (kiểm tra trên toàn bộ ảnh mẫu và vector trung tâm của các tài khoản khác để bảo vệ ràng buộc 1-1).
        /// </summary>
        public (int MaNV, float Similarity)? FindDuplicateStaffFace(
            ReadOnlySpan<float> candidateEmbedding,
            IEnumerable<(int MaNV, byte[] FaceEmbedding)> otherStaffFaces)
        {
            int? bestMaNV = null;
            float bestSim = -1f;

            foreach (var (otherMaNV, rawBytes) in otherStaffFaces)
            {
                var otherVec = DeserializeEmbedding(rawBytes);
                if (otherVec == null) continue;

                float sim = ComputeCosineSimilarity(candidateEmbedding, otherVec);
                if (sim >= DuplicateAccountThreshold && sim > bestSim)
                {
                    bestSim = sim;
                    bestMaNV = otherMaNV;
                }
            }

            return bestMaNV.HasValue ? (bestMaNV.Value, bestSim) : null;
        }

        public static byte[] SerializeEmbedding(float[] embedding)
        {
            if (embedding.Length != EmbeddingLength)
                throw new ArgumentException($"Expected {EmbeddingLength} floats.", nameof(embedding));

            byte[] bytes = new byte[EmbeddingLength * sizeof(float)];
            Buffer.BlockCopy(embedding, 0, bytes, 0, bytes.Length);
            return bytes;
        }

        public static float[]? DeserializeEmbedding(byte[]? bytes)
        {
            if (bytes == null || bytes.Length != EmbeddingLength * sizeof(float))
                return null;

            float[] vec = new float[EmbeddingLength];
            Buffer.BlockCopy(bytes, 0, vec, 0, bytes.Length);
            return TryNormalizeL2(vec) ? vec : null;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            (_detector as IDisposable)?.Dispose();
            (_embedder as IDisposable)?.Dispose();
            _detectorSessionOptions?.Dispose();
            _embedderSessionOptions?.Dispose();
            _inferenceLock.Dispose();
        }
    }
}
