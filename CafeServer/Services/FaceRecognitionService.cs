using CafeShared.DTOs;
using FaceAiSharp;
using Microsoft.ML.OnnxRuntime;
using OnnxSessionOptions = Microsoft.ML.OnnxRuntime.SessionOptions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace CafeServer.Services
{
    public sealed record FacePoseGeometry(
        float YawRatio,
        float RollDeg,
        float PitchRatio,
        float InterOcularDistPx,
        float FaceCenterXNorm,
        float FaceCenterYNorm,
        float FaceAreaRatio);

    public sealed record FaceExtractionResult(
        bool Success,
        float[]? Embedding,
        byte[]? EmbeddingBytes,
        float DetectionConfidence,
        string? CroppedPortraitBase64,
        string? ErrorMessage,
        FacePoseGeometry? Pose = null)
    {
        public static FaceExtractionResult Fail(string message)
            => new(false, null, null, 0f, null, message, null);

        public static FaceExtractionResult Ok(
            float[] embedding,
            byte[] embeddingBytes,
            float confidence,
            string croppedPortraitBase64,
            FacePoseGeometry? pose = null)
            => new(true, embedding, embeddingBytes, confidence, croppedPortraitBase64, null, pose);
    }

    public sealed record ActiveLivenessResult(
        bool Success,
        FaceExtractionResult? PrimaryExtraction,
        string ChallengeCode,
        float ObservedDeltaYaw,
        float ObservedDeltaRollDeg,
        float MinInterFrameSimilarity,
        double MaxPixelDiff,
        int FramesAnalyzed,
        string? SummaryText,
        string? ErrorMessage)
    {
        public static ActiveLivenessResult Fail(
            string challengeCode,
            string message,
            float deltaYaw = 0f,
            float deltaRollDeg = 0f,
            float minSim = 0f,
            double maxPixelDiff = 0.0,
            int frames = 0)
            => new(false, null, challengeCode, deltaYaw, deltaRollDeg, minSim, maxPixelDiff, frames, null, message);

        public static ActiveLivenessResult Ok(
            FaceExtractionResult primary,
            string challengeCode,
            float deltaYaw,
            float deltaRollDeg,
            float minSim,
            double maxPixelDiff,
            int frames,
            string summary)
            => new(true, primary, challengeCode, deltaYaw, deltaRollDeg, minSim, maxPixelDiff, frames, summary, null);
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

        private const int MaxInferenceDimension = 960;
        private const int MinImageDimension = 80;
        private const int MaxImageDimension = 6000;
        private const float MinFacePixelSize = 48f;
        private const float MinSecondaryFacePixelSize = 30f;
        private const double MinSharpnessLaplacianVar = 1.5;

        private readonly SemaphoreSlim _inferenceLock = new(1, 1);
        private readonly ConcurrentDictionary<int, (string Challenge, DateTime ExpiresUtc)> _shiftChallenges = new();
        private OnnxSessionOptions? _detectorSessionOptions;
        private OnnxSessionOptions? _embedderSessionOptions;
        private IFaceDetectorWithLandmarks? _detector;
        private IFaceEmbeddingsGenerator? _embedder;
        private bool _disposed;

        public bool IsEnabled { get; private set; }
        public bool AllowUploadForAllStaff { get; private set; }
        public bool RequireLiveness { get; private set; }
        public float LivenessMinYawDelta { get; }
        public float LivenessMinRollDeltaDeg { get; }
        public float LivenessMinSamePersonSim { get; }
        public float MatchThreshold { get; }
        public float DuplicateAccountThreshold { get; }
        public float SamePersonEnrollThreshold { get; }
        public float MinDetectionConfidence { get; }
        public float MultiFaceDetectionConfidence { get; }
        public float MinFaceSizeRatio { get; }

        public FaceRecognitionService(IConfiguration configuration)
        {
            var section = configuration.GetSection("FaceVerificationSettings");
            IsEnabled = section.GetValue("Enabled", true);
            AllowUploadForAllStaff = section.GetValue("AllowUploadForAllStaff", false);
            RequireLiveness = section.GetValue("RequireLiveness", true);
            LivenessMinYawDelta = Math.Clamp(section.GetValue("LivenessMinYawDelta", 0.065f), 0.03f, 0.25f);
            LivenessMinRollDeltaDeg = Math.Clamp(section.GetValue("LivenessMinRollDeltaDeg", 7.5f), 4.0f, 25.0f);
            LivenessMinSamePersonSim = Math.Clamp(section.GetValue("LivenessMinSamePersonSim", 0.38f), 0.25f, 0.70f);
            MatchThreshold = Math.Clamp(section.GetValue("MatchThreshold", 0.48f), 0.35f, 0.85f);
            DuplicateAccountThreshold = Math.Clamp(section.GetValue("DuplicateAccountThreshold", 0.50f), 0.38f, 0.85f);
            SamePersonEnrollThreshold = Math.Clamp(section.GetValue("SamePersonEnrollThreshold", 0.42f), 0.32f, 0.80f);
            MinDetectionConfidence = Math.Clamp(section.GetValue("MinDetectionConfidence", 0.65f), 0.45f, 0.95f);
            MultiFaceDetectionConfidence = Math.Clamp(section.GetValue("MultiFaceDetectionConfidence", 0.55f), 0.40f, 0.90f);
            MinFaceSizeRatio = Math.Clamp(section.GetValue("MinFaceSizeRatio", 0.05f), 0.03f, 0.40f);
        }

        public void SetRuntimePolicy(bool? enabled = null, bool? allowUploadForAllStaff = null, bool? requireLiveness = null)
        {
            if (enabled.HasValue) IsEnabled = enabled.Value;
            if (allowUploadForAllStaff.HasValue) AllowUploadForAllStaff = allowUploadForAllStaff.Value;
            if (requireLiveness.HasValue) RequireLiveness = requireLiveness.Value;
        }

        public string IssueShiftLivenessChallenge(int maNV)
        {
            PruneShiftChallenges();
            string challenge = LivenessChallenges.PickRandom();
            _shiftChallenges[maNV] = (challenge, DateTime.UtcNow.AddMinutes(10));
            return challenge;
        }

        public string? ResolveShiftLivenessChallenge(int maNV, string? clientChallenge)
        {
            PruneShiftChallenges();
            if (_shiftChallenges.TryGetValue(maNV, out var entry) && entry.ExpiresUtc > DateTime.UtcNow)
                return entry.Challenge;

            return LivenessChallenges.IsValid(clientChallenge)
                ? LivenessChallenges.Normalize(clientChallenge)
                : null;
        }

        public void ConsumeShiftLivenessChallenge(int maNV)
        {
            _shiftChallenges.TryRemove(maNV, out _);
        }

        private void PruneShiftChallenges()
        {
            if (_shiftChallenges.Count <= 200) return;
            DateTime nowUtc = DateTime.UtcNow;
            foreach (var kv in _shiftChallenges)
            {
                if (kv.Value.ExpiresUtc <= nowUtc)
                    _shiftChallenges.TryRemove(kv.Key, out _);
            }
        }

        public static bool ValidateLivenessFrameSet(
            string? primaryBase64,
            IReadOnlyList<string>? livenessFramesBase64,
            out string normalizedPrimary,
            out List<byte[]> frameBytesList,
            out string? errorMessage)
        {
            normalizedPrimary = string.Empty;
            frameBytesList = new List<byte[]>();

            var rawFrames = new List<string>();
            if (livenessFramesBase64 != null)
            {
                foreach (var f in livenessFramesBase64)
                {
                    if (!string.IsNullOrWhiteSpace(f))
                        rawFrames.Add(f.Trim());
                }
            }

            if (!string.IsNullOrWhiteSpace(primaryBase64))
            {
                string trimmedPrimary = primaryBase64.Trim();
                if (rawFrames.Count == 0 || !string.Equals(rawFrames[0], trimmedPrimary, StringComparison.Ordinal))
                {
                    rawFrames.Insert(0, trimmedPrimary);
                }
            }

            if (rawFrames.Count < 2)
            {
                errorMessage = "Xác thực chống giả mạo (Active Liveness) yêu cầu tối thiểu 2–3 khung hình cử động trực tiếp từ webcam.";
                return false;
            }

            if (rawFrames.Count > 4)
            {
                rawFrames = rawFrames.Take(4).ToList();
            }

            var seenHashes = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < rawFrames.Count; i++)
            {
                if (!ValidatePhotoBase64(rawFrames[i], out string norm, out byte[] bytes, out string? frameErr))
                {
                    errorMessage = $"Khung hình Liveness #{i + 1} không hợp lệ: {frameErr}";
                    return false;
                }

                if (i == 0) normalizedPrimary = norm;

                string sha = Convert.ToHexString(SHA256.HashData(bytes));
                if (!seenHashes.Add(sha))
                {
                    errorMessage = "Phát hiện khung hình tĩnh bị lặp lại giống hệt nhau (nghi ngờ giả mạo bằng ảnh tĩnh). Vui lòng quay trực tiếp trước webcam và thực hiện cử động theo hướng dẫn!";
                    return false;
                }

                frameBytesList.Add(bytes);
            }

            errorMessage = null;
            return true;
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

            long totalAvailMem = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            int intraThreads = totalAvailMem > 0 && totalAvailMem < 1_500_000_000
                ? 1
                : Math.Clamp(Environment.ProcessorCount, 1, 2);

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
            if (!IsEnabled)
                return FaceExtractionResult.Fail("Xác thực khuôn mặt AI đang tạm tắt trên máy chủ (FaceVerificationSettings:Enabled = false).");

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
                    float fallbackRotationDeg = 0f;
                    try
                    {
                        var candidateFaces = DetectCandidateFaces(workingImg);

                        // Khôi phục 1: Ảnh quá tối hoặc ngược sáng -> tăng sáng/tương phản tạm để SCRFD tìm mốc trên cùng tọa độ
                        if (candidateFaces.Count == 0)
                        {
                            using var boosted = workingImg.Clone(ctx => ctx.Brightness(1.38f).Contrast(1.25f));
                            candidateFaces = DetectCandidateFaces(boosted);
                        }

                        // Khôi phục 2: Ảnh chụp nghiêng đầu ±18° (thường gặp khi chụp điện thoại hoặc thử thách nghiêng đầu)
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
                                    fallbackRotationDeg = angle;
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

                        // Tính toán hình học tư thế đầu từ 5 điểm mốc SCRFD (mắt trái, mắt phải, đầu mũi, 2 khóe miệng)
                        var pose = ComputeFacePoseGeometry(face.Landmarks, face.Box, workingImg.Width, workingImg.Height, fallbackRotationDeg);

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
                        return FaceExtractionResult.Ok(embedding, bytes, confidence, portraitBase64, pose);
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

        /// <summary>
        /// Xác thực Active Liveness chống giả mạo bằng ảnh tĩnh / màn hình điện thoại trên chuỗi 2-3 khung hình webcam:
        /// 1. Kiểm tra biến thiên điểm ảnh giữa các frame (chặn tuyệt đối gửi lại ảnh tĩnh).
        /// 2. Phát hiện duy nhất 1 khuôn mặt + 5 điểm landmark SCRFD trên mọi frame.
        /// 3. Kiểm tra dịch chuyển hình học 3D của 5 điểm landmark (Yaw của đầu mũi so với đường mắt-miệng, Roll nghiêng trục mắt) khớp đúng thử thách ngẫu nhiên.
        /// 4. Đối chiếu ArcFace embedding giữa Frame 1 (chính diện) và các frame tiếp theo để đảm bảo cùng 1 người xuyên suốt phiên quét.
        /// </summary>
        public async Task<ActiveLivenessResult> VerifyActiveLivenessAndExtractAsync(
            IReadOnlyList<byte[]> frameBytesList,
            string? challengeCode,
            CancellationToken ct = default)
        {
            string normalizedChallenge = LivenessChallenges.Normalize(challengeCode);
            string instruction = LivenessChallenges.GetInstruction(normalizedChallenge);

            if (!IsEnabled)
                return ActiveLivenessResult.Fail(normalizedChallenge, "Xác thực khuôn mặt AI đang tạm tắt trên máy chủ.");

            if (frameBytesList == null || frameBytesList.Count < 2)
            {
                return ActiveLivenessResult.Fail(
                    normalizedChallenge,
                    "Thiếu khung hình Active Liveness (cần 2–3 khung hình từ webcam). Vui lòng thực hiện quét cử động lại.");
            }

            // Bước 1: Kiểm tra chênh lệch điểm ảnh giữa các khung hình để chặn giả mạo ảnh tĩnh / đóng băng frame
            var thumbs = new List<byte[]>(frameBytesList.Count);
            foreach (var raw in frameBytesList)
            {
                byte[]? thumb = ComputeGrayThumbnail64(raw);
                if (thumb == null)
                    return ActiveLivenessResult.Fail(normalizedChallenge, "Không thể giải mã một trong các khung hình Liveness.");
                thumbs.Add(thumb);
            }

            double maxPixelDiff = 0.0;
            for (int i = 1; i < thumbs.Count; i++)
            {
                double diffFromBase = ComputeMeanAbsDiff(thumbs[0], thumbs[i]);
                double diffPrev = ComputeMeanAbsDiff(thumbs[i - 1], thumbs[i]);
                maxPixelDiff = Math.Max(maxPixelDiff, Math.Max(diffFromBase, diffPrev));
            }

            if (maxPixelDiff < 2.2)
            {
                return ActiveLivenessResult.Fail(
                    normalizedChallenge,
                    $"Phát hiện khung hình tĩnh (độ biến thiên ảnh {maxPixelDiff:F1} quá thấp — nghi ngờ dùng ảnh in/màn hình điện thoại). Vui lòng thực hiện trực tiếp '{instruction}' trước webcam!",
                    maxPixelDiff: maxPixelDiff,
                    frames: frameBytesList.Count);
            }

            // Bước 2: Trích xuất khuôn mặt + 5 landmark SCRFD + embedding trên từng khung hình
            var extractions = new List<FaceExtractionResult>(frameBytesList.Count);
            for (int i = 0; i < frameBytesList.Count; i++)
            {
                var ext = await ExtractSingleFaceAsync(frameBytesList[i], isUploadPhoto: false, ct);
                if (!ext.Success || ext.Embedding == null || ext.EmbeddingBytes == null || ext.Pose == null)
                {
                    return ActiveLivenessResult.Fail(
                        normalizedChallenge,
                        $"Khung hình Liveness #{i + 1}/{frameBytesList.Count} không đạt chuẩn: {ext.ErrorMessage ?? "Không phát hiện đủ 5 điểm đặc trưng khuôn mặt."}",
                        maxPixelDiff: maxPixelDiff,
                        frames: i + 1);
                }
                extractions.Add(ext);
            }

            var baseline = extractions[0];
            var basePose = baseline.Pose!;

            // Bước 3: Đối chiếu cùng 1 khuôn mặt xuyên suốt chuỗi frame (chống tráo người giữa chừng)
            float minInterFrameSim = 1.0f;
            for (int i = 1; i < extractions.Count; i++)
            {
                float sim = ComputeCosineSimilarity(baseline.Embedding!, extractions[i].Embedding!);
                if (sim < minInterFrameSim) minInterFrameSim = sim;
            }

            if (minInterFrameSim < LivenessMinSamePersonSim)
            {
                int simPct = ToSimilarityPercent(minInterFrameSim);
                int reqPct = ToSimilarityPercent(LivenessMinSamePersonSim);
                Console.WriteLine($"[LIVENESS-REJECT] Cross-frame face swap detected: minSim={minInterFrameSim:F3} < {LivenessMinSamePersonSim:F2}");
                return ActiveLivenessResult.Fail(
                    normalizedChallenge,
                    $"Phát hiện khuôn mặt thay đổi giữa các khung hình (độ đồng nhất chỉ {simPct}%, yêu cầu tối thiểu {reqPct}%). Vui lòng giữ nguyên 1 người duy nhất trong suốt quá trình quét Liveness!",
                    minSim: minInterFrameSim,
                    maxPixelDiff: maxPixelDiff,
                    frames: extractions.Count);
            }

            // Bước 4: Kiểm tra dịch chuyển hình học 5 điểm landmark SCRFD khớp đúng thử thách ngẫu nhiên
            float minDeltaYaw = float.MaxValue;
            float maxDeltaYaw = float.MinValue;
            float maxSignedDeltaRoll = 0f;
            float maxAbsDeltaRoll = 0f;

            for (int i = 1; i < extractions.Count; i++)
            {
                var p = extractions[i].Pose!;
                float dYaw = p.YawRatio - basePose.YawRatio;
                float dRoll = p.RollDeg - basePose.RollDeg;

                if (dYaw < minDeltaYaw) minDeltaYaw = dYaw;
                if (dYaw > maxDeltaYaw) maxDeltaYaw = dYaw;
                if (MathF.Abs(dRoll) > maxAbsDeltaRoll)
                {
                    maxAbsDeltaRoll = MathF.Abs(dRoll);
                    maxSignedDeltaRoll = dRoll;
                }
            }

            bool posePassed;
            float observedYaw = MathF.Abs(minDeltaYaw) >= MathF.Abs(maxDeltaYaw) ? minDeltaYaw : maxDeltaYaw;
            string? failHint = null;

            switch (normalizedChallenge)
            {
                case LivenessChallenges.TurnLeft:
                    observedYaw = minDeltaYaw;
                    posePassed = minDeltaYaw <= -LivenessMinYawDelta;
                    if (!posePassed)
                    {
                        failHint = maxDeltaYaw >= LivenessMinYawDelta
                            ? "Hệ thống ghi nhận bạn xoay sang PHẢI thay vì sang TRÁI. Hãy xoay đầu về phía mũi tên TRÁI trên màn hình!"
                            : $"Chưa ghi nhận chuyển động xoay đầu sang TRÁI đủ rõ trên 5 điểm landmark (nghi ngờ ảnh tĩnh/màn hình phẳng). Hãy nhìn thẳng ở bước 1 rồi xoay nhẹ đầu sang TRÁI (~15–20°).";
                    }
                    break;

                case LivenessChallenges.TurnRight:
                    observedYaw = maxDeltaYaw;
                    posePassed = maxDeltaYaw >= LivenessMinYawDelta;
                    if (!posePassed)
                    {
                        failHint = minDeltaYaw <= -LivenessMinYawDelta
                            ? "Hệ thống ghi nhận bạn xoay sang TRÁI thay vì sang PHẢI. Hãy xoay đầu về phía mũi tên PHẢI trên màn hình!"
                            : $"Chưa ghi nhận chuyển động xoay đầu sang PHẢI đủ rõ trên 5 điểm landmark (nghi ngờ ảnh tĩnh/màn hình phẳng). Hãy nhìn thẳng ở bước 1 rồi xoay nhẹ đầu sang PHẢI (~15–20°).";
                    }
                    break;

                case LivenessChallenges.TiltHead:
                    posePassed = maxAbsDeltaRoll >= LivenessMinRollDeltaDeg;
                    if (!posePassed)
                    {
                        failHint = $"Chưa ghi nhận góc nghiêng đầu đủ rõ (đo được {maxAbsDeltaRoll:F1}°, yêu cầu ≥ {LivenessMinRollDeltaDeg:F1}°). Hãy giữ thẳng ở bước 1 rồi nghiêng nhẹ đầu sang một bên!";
                    }
                    break;

                default:
                    posePassed = MathF.Abs(observedYaw) >= LivenessMinYawDelta || maxAbsDeltaRoll >= LivenessMinRollDeltaDeg;
                    if (!posePassed)
                        failHint = "Chưa phát hiện cử động đầu sống động hợp lệ. Vui lòng thử lại trực tiếp trước webcam.";
                    break;
            }

            if (!posePassed)
            {
                Console.WriteLine($"[LIVENESS-REJECT] Challenge={normalizedChallenge} dYaw={observedYaw:F3} dRoll={maxSignedDeltaRoll:F1}° minSim={minInterFrameSim:F3} pixDiff={maxPixelDiff:F1}");
                return ActiveLivenessResult.Fail(
                    normalizedChallenge,
                    $"Xác thực chống giả mạo (Active Liveness) không đạt! {failHint}",
                    deltaYaw: observedYaw,
                    deltaRollDeg: maxSignedDeltaRoll,
                    minSim: minInterFrameSim,
                    maxPixelDiff: maxPixelDiff,
                    frames: extractions.Count);
            }

            int interSimPct = ToSimilarityPercent(minInterFrameSim);
            string summary = normalizedChallenge == LivenessChallenges.TiltHead
                ? $"Liveness OK ({extractions.Count} frame • ΔRoll={maxSignedDeltaRoll:+0.0;-0.0}° • đồng nhất {interSimPct}%)"
                : $"Liveness OK ({extractions.Count} frame • ΔYaw={observedYaw:+0.00;-0.00} • đồng nhất {interSimPct}%)";

            Console.WriteLine($"[LIVENESS-PASS] Challenge={normalizedChallenge} -> {summary} (pixDiff={maxPixelDiff:F1})");
            return ActiveLivenessResult.Ok(
                baseline,
                normalizedChallenge,
                observedYaw,
                maxSignedDeltaRoll,
                minInterFrameSim,
                maxPixelDiff,
                extractions.Count,
                summary);
        }

        private static FacePoseGeometry? ComputeFacePoseGeometry(
            IReadOnlyList<PointF> landmarks,
            RectangleF box,
            int imgWidth,
            int imgHeight,
            float fallbackRotationDeg)
        {
            if (landmarks == null || landmarks.Count < 5 || imgWidth <= 0 || imgHeight <= 0)
                return null;

            // Sắp xếp theo trục Y để tự động phân biệt 2 mắt (trên cùng), đầu mũi (giữa), 2 khóe miệng (dưới cùng)
            var byY = landmarks.Take(5).OrderBy(p => p.Y).ToArray();
            PointF eyeL = byY[0].X <= byY[1].X ? byY[0] : byY[1];
            PointF eyeR = byY[0].X <= byY[1].X ? byY[1] : byY[0];
            PointF nose = byY[2];
            PointF mouthL = byY[3].X <= byY[4].X ? byY[3] : byY[4];
            PointF mouthR = byY[3].X <= byY[4].X ? byY[4] : byY[3];

            float dx = eyeR.X - eyeL.X;
            float dy = eyeR.Y - eyeL.Y;
            float iod = MathF.Sqrt((dx * dx) + (dy * dy));
            if (iod < 8f) return null;

            float ux = dx / iod;
            float uy = dy / iod;
            float vx = -uy;
            float vy = ux;

            float eyeMidX = (eyeL.X + eyeR.X) * 0.5f;
            float eyeMidY = (eyeL.Y + eyeR.Y) * 0.5f;
            float mouthMidX = (mouthL.X + mouthR.X) * 0.5f;
            float mouthMidY = (mouthL.Y + mouthR.Y) * 0.5f;

            // Trục tâm khuôn mặt tại độ cao sống mũi (55% từ mắt tới miệng)
            float axisX = (eyeMidX * 0.55f) + (mouthMidX * 0.45f);
            float axisY = (eyeMidY * 0.55f) + (mouthMidY * 0.45f);

            float nx = nose.X - axisX;
            float ny = nose.Y - axisY;

            // Độ lệch ngang 3D của chóp mũi so với trục mắt-miệng chuẩn hóa theo khoảng cách 2 mắt (bất biến với tịnh tiến & zoom ảnh phẳng 2D)
            float yawRatio = ((nx * ux) + (ny * uy)) / iod;

            float eyeToMouthDist = MathF.Max(10f, ((mouthMidX - eyeMidX) * vx) + ((mouthMidY - eyeMidY) * vy));
            float noseDownDist = ((nose.X - eyeMidX) * vx) + ((nose.Y - eyeMidY) * vy);
            float pitchRatio = noseDownDist / eyeToMouthDist;

            // Góc nghiêng đầu Roll (độ) sau khi bù góc xoay khôi phục nếu có
            float rollDeg = (MathF.Atan2(dy, dx) * (180f / MathF.PI)) - fallbackRotationDeg;

            float centerXNorm = (box.X + box.Width * 0.5f) / imgWidth;
            float centerYNorm = (box.Y + box.Height * 0.5f) / imgHeight;
            float areaRatio = (box.Width * box.Height) / MathF.Max(1f, imgWidth * (float)imgHeight);

            return new FacePoseGeometry(yawRatio, rollDeg, pitchRatio, iod, centerXNorm, centerYNorm, areaRatio);
        }

        private static byte[]? ComputeGrayThumbnail64(byte[] imageBytes)
        {
            try
            {
                using var img = Image.Load<Rgb24>(imageBytes);
                img.Mutate(x => x.AutoOrient().Resize(64, 64));
                byte[] gray = new byte[64 * 64];
                img.ProcessPixelRows(acc =>
                {
                    for (int y = 0; y < 64; y++)
                    {
                        var row = acc.GetRowSpan(y);
                        int rowOffset = y * 64;
                        for (int x = 0; x < 64; x++)
                        {
                            var p = row[x];
                            gray[rowOffset + x] = (byte)Math.Clamp((int)Math.Round(0.299 * p.R + 0.587 * p.G + 0.114 * p.B), 0, 255);
                        }
                    }
                });
                return gray;
            }
            catch
            {
                return null;
            }
        }

        private static double ComputeMeanAbsDiff(byte[] a, byte[] b)
        {
            if (a.Length != b.Length || a.Length == 0) return 0.0;
            long sum = 0;
            for (int i = 0; i < a.Length; i++)
                sum += Math.Abs(a[i] - b[i]);
            return sum / (double)a.Length;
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
