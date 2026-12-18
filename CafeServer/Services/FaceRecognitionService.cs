using FaceAiSharp;
using Microsoft.ML.OnnxRuntime;
using OnnxSessionOptions = Microsoft.ML.OnnxRuntime.SessionOptions;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace CafeServer.Services
{
    public sealed record FaceExtractionResult(
        bool Success,
        float[]? Embedding,
        byte[]? EmbeddingBytes,
        float DetectionConfidence,
        string? ErrorMessage)
    {
        public static FaceExtractionResult Fail(string message) => new(false, null, null, 0f, message);
        public static FaceExtractionResult Ok(float[] embedding, byte[] embeddingBytes, float confidence)
            => new(true, embedding, embeddingBytes, confidence, null);
    }

    /// <summary>
    /// Dịch vụ xác thực danh tính khuôn mặt AI chạy hoàn toàn cục bộ trên máy chủ bằng SCRFD (phát hiện + 5 điểm mốc)
    /// và ArcFace LResNet100E-IR INT8 (vector đặc trưng 512 chiều).
    /// Khởi tạo lười (lazy) & giới hạn đồng thời 1 tác vụ inference để tối ưu RAM (~140MB) trên Docker / Render Free Tier.
    /// </summary>
    public sealed class FaceRecognitionService : IDisposable
    {
        public const string CurrentModelVersion = "ArcFace-LResNet100E-IR-int8";
        public const int EmbeddingLength = 512;
        public const int MaxBase64PhotoLength = 600_000; // ~450KB JPEG/PNG

        private const int MaxInferenceDimension = 960;
        private const int MinImageDimension = 80;
        private const int MaxImageDimension = 4096;
        private const float MinFacePixelSize = 48f;
        private const float MinSecondaryFacePixelSize = 28f;

        private readonly SemaphoreSlim _inferenceLock = new(1, 1);
        private OnnxSessionOptions? _detectorSessionOptions;
        private OnnxSessionOptions? _embedderSessionOptions;
        private IFaceDetectorWithLandmarks? _detector;
        private IFaceEmbeddingsGenerator? _embedder;
        private bool _disposed;

        public float MatchThreshold { get; }
        public float DuplicateAccountThreshold { get; }
        public float MinDetectionConfidence { get; }
        public float MultiFaceDetectionConfidence { get; }
        public float MinFaceSizeRatio { get; }

        public FaceRecognitionService(IConfiguration configuration)
        {
            var section = configuration.GetSection("FaceVerificationSettings");
            MatchThreshold = Math.Clamp(section.GetValue("MatchThreshold", 0.45f), 0.30f, 0.85f);
            DuplicateAccountThreshold = Math.Clamp(section.GetValue("DuplicateAccountThreshold", 0.48f), 0.35f, 0.85f);
            MinDetectionConfidence = Math.Clamp(section.GetValue("MinDetectionConfidence", 0.65f), 0.45f, 0.95f);
            MultiFaceDetectionConfidence = Math.Clamp(section.GetValue("MultiFaceDetectionConfidence", 0.55f), 0.40f, 0.90f);
            MinFaceSizeRatio = Math.Clamp(section.GetValue("MinFaceSizeRatio", 0.08f), 0.04f, 0.40f);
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
                errorMessage = "Ảnh chấm công không hợp lệ.";
                return false;
            }

            bool isJpeg = bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
            bool isPng = bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
            if (!isJpeg && !isPng)
            {
                errorMessage = "Ảnh chấm công phải là định dạng JPEG hoặc PNG hợp lệ.";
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
            errorMessage = "Nguồn ảnh chấm công không hợp lệ (chỉ hỗ trợ Webcam hoặc Upload).";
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
            Console.WriteLine($"[FACE-AI] Đã khởi tạo mô hình SCRFD + {CurrentModelVersion} (Match>={MatchThreshold:F2}, Dup>={DuplicateAccountThreshold:F2}).");
        }

        /// <summary>
        /// Phân tích ảnh chụp: yêu cầu có DUY NHẤT 1 khuôn mặt rõ nét (đủ 5 điểm mốc, đủ kích thước, không bị cắt góc)
        /// và trích xuất vector đặc trưng 512 chiều chuẩn hóa L2.
        /// </summary>
        public async Task<FaceExtractionResult> ExtractSingleFaceAsync(byte[] imageBytes, CancellationToken ct = default)
        {
            if (imageBytes == null || imageBytes.Length < 8)
                return FaceExtractionResult.Fail("Dữ liệu ảnh không hợp lệ.");

            Image<Rgb24>? img = null;
            try
            {
                img = Image.Load<Rgb24>(imageBytes);
            }
            catch
            {
                return FaceExtractionResult.Fail("Không thể giải mã ảnh khuôn mặt. Vui lòng chụp lại ảnh JPEG hoặc PNG hợp lệ.");
            }

            try
            {
                img.Mutate(x => x.AutoOrient());

                if (img.Width < MinImageDimension || img.Height < MinImageDimension)
                    return FaceExtractionResult.Fail("Độ phân giải ảnh quá nhỏ để xác thực khuôn mặt. Vui lòng chụp lại.");

                if (img.Width > MaxImageDimension || img.Height > MaxImageDimension)
                    return FaceExtractionResult.Fail("Kích thước ảnh vượt quá giới hạn xử lý cho phép.");

                int maxSide = Math.Max(img.Width, img.Height);
                if (maxSide > MaxInferenceDimension)
                {
                    double scale = MaxInferenceDimension / (double)maxSide;
                    int newW = Math.Max(1, (int)Math.Round(img.Width * scale));
                    int newH = Math.Max(1, (int)Math.Round(img.Height * scale));
                    img.Mutate(x => x.Resize(newW, newH));
                }

                await _inferenceLock.WaitAsync(ct);
                try
                {
                    EnsureModelsLoaded();

                    var rawFaces = _detector!.DetectFaces(img);
                    var candidateFaces = rawFaces
                        .Where(f => (f.Confidence ?? 0f) >= MultiFaceDetectionConfidence
                                 && f.Box.Width >= MinSecondaryFacePixelSize
                                 && f.Box.Height >= MinSecondaryFacePixelSize)
                        .OrderByDescending(f => f.Box.Width * f.Box.Height)
                        .ToList();

                    if (candidateFaces.Count == 0)
                    {
                        return FaceExtractionResult.Fail(
                            "Không phát hiện khuôn mặt người rõ ràng trong ảnh. Vui lòng nhìn thẳng vào camera ở nơi đủ ánh sáng và không che khuất khuôn mặt.");
                    }

                    if (candidateFaces.Count > 1)
                    {
                        return FaceExtractionResult.Fail(
                            $"Phát hiện {candidateFaces.Count} khuôn mặt trong khung hình. Vui lòng chỉ có duy nhất 1 người (chính chủ tài khoản) khi chụp xác thực.");
                    }

                    var face = candidateFaces[0];
                    float confidence = face.Confidence ?? 0f;
                    if (confidence < MinDetectionConfidence)
                    {
                        return FaceExtractionResult.Fail(
                            "Khuôn mặt chưa đủ rõ nét để xác thực danh tính. Vui lòng giữ thẳng mặt, đủ sáng và chụp lại.");
                    }

                    if (face.Landmarks == null || face.Landmarks.Count < 5)
                    {
                        return FaceExtractionResult.Fail(
                            "Không nhận diện đủ các điểm đặc trưng khuôn mặt (mắt, mũi, miệng). Vui lòng nhìn thẳng vào camera.");
                    }

                    float maxSizeRatio = Math.Max(face.Box.Width / img.Width, face.Box.Height / img.Height);
                    if (face.Box.Width < MinFacePixelSize || face.Box.Height < MinFacePixelSize || maxSizeRatio < MinFaceSizeRatio)
                    {
                        return FaceExtractionResult.Fail(
                            "Khuôn mặt quá nhỏ hoặc quá xa camera. Vui lòng đưa mặt lại gần chính giữa khung oval rồi chụp lại.");
                    }

                    foreach (var pt in face.Landmarks)
                    {
                        if (pt.X < -4f || pt.X > img.Width + 4f || pt.Y < -4f || pt.Y > img.Height + 4f)
                        {
                            return FaceExtractionResult.Fail(
                                "Khuôn mặt bị lệch hoặc cắt mép khung hình. Vui lòng căn chỉnh toàn bộ khuôn mặt nằm trong khung oval.");
                        }
                    }

                    _embedder!.AlignFaceUsingLandmarks(img, face.Landmarks);
                    float[] embedding = _embedder.GenerateEmbedding(img);

                    if (!TryNormalizeL2(embedding))
                    {
                        return FaceExtractionResult.Fail(
                            "Không trích xuất được đặc trưng khuôn mặt hợp lệ. Vui lòng chụp lại ở điều kiện ánh sáng tốt hơn.");
                    }

                    byte[] bytes = SerializeEmbedding(embedding);
                    return FaceExtractionResult.Ok(embedding, bytes, confidence);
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
                img.Dispose();
            }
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
        /// (đảm bảo ràng buộc 1-1: 1 khuôn mặt chỉ gắn với duy nhất 1 tài khoản).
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
