using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace ArrangeTool
{
    public enum Verdict { Candidate, Review, Keep }

    public sealed class Finding
    {
        public string Path;
        public string RelativePath;
        public string Reason;
        public string ReferencePath;
        public string Category;
        public long Size;
        public DateTime Modified;
        public Verdict Verdict;
        public string Name { get { return System.IO.Path.GetFileName(Path); } }
        public string Extension { get { return System.IO.Path.GetExtension(Path); } }
        public bool IsInRoot { get { return String.Equals(RelativePath, Name, StringComparison.Ordinal); } }
    }

    public sealed class ScanResult
    {
        public string Root { get; internal set; }
        public readonly List<Finding> Files = new List<Finding>();
        public int Unreadable;
        public int Skipped;
    }

    public static class Cleanup
    {
        public const string OrganizedFolder = "_Da sap xep";
        private const FileAttributes Excluded = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;
        private static readonly Dictionary<string, string> Categories = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Temporary = new HashSet<string>(new[] { ".tmp", ".temp" }, StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Partial = new HashSet<string>(new[] { ".crdownload", ".part", ".download", ".opdownload" }, StringComparer.OrdinalIgnoreCase);

        static Cleanup()
        {
            Register("Hình ảnh", ".jpg .jpeg .png .gif .webp .bmp .heic .tiff .svg .avif .raw");
            Register("Video", ".mp4 .mov .mkv .avi .webm .m4v .wmv");
            Register("Âm thanh", ".mp3 .wav .flac .aac .ogg .m4a .wma");
            Register("Tài liệu", ".pdf .doc .docx .xls .xlsx .ppt .pptx .txt .md .csv .rtf .odt .ods .odp");
            Register("Tệp nén", ".zip .rar .7z .tar .gz .bz2 .xz");
            Register("Bộ cài", ".exe .msi .msix .appx");
        }

        private static void Register(string name, string extensions)
        {
            foreach (string extension in extensions.Split(' ')) Categories.Add(extension, name);
        }

        public static string ValidateRoot(string path)
        {
            string fullPath = Path.GetFullPath(path);
            for (DirectoryInfo dir = new DirectoryInfo(fullPath); dir != null; dir = dir.Parent)
            {
                FileAttributes attributes = File.GetAttributes(dir.FullName);
                if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != FileAttributes.Directory)
                    throw new IOException("Hãy chọn một thư mục thực, không đi qua liên kết hoặc điểm nối.");
                if (dir.Parent != null && (attributes & FileAttributes.System) != 0)
                    throw new IOException("Thư mục được bảo vệ: Windows đánh dấu " + dir.FullName + " là thư mục hệ thống.");
            }
            if ((File.GetAttributes(fullPath) & Excluded) != 0)
                throw new IOException("Hãy chọn thư mục hiển thị và không thuộc hệ thống.");
            return new DirectoryInfo(fullPath).FullName;
        }

        private static string Prefix(string path) { return path.TrimEnd('\\', '/') + Path.DirectorySeparatorChar; }

        public static ScanResult Scan(string path, bool recursive, bool duplicates, CancellationToken token,
            Action<int, int?> reportProgress = null)
        {
            string root = FolderProtection.ValidateSelection(path);
            string prefix = Prefix(root);
            var directories = new Stack<string>();
            var result = new ScanResult { Root = root };
            DateTime now = DateTime.UtcNow;
            directories.Push(root);
            while (directories.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                string directory = directories.Pop();
                try
                {
                    foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            FileAttributes attributes = File.GetAttributes(entry);
                            if ((attributes & Excluded) != 0) { result.Skipped++; continue; }
                            if ((attributes & FileAttributes.Directory) != 0)
                            {
                                if (String.Equals(entry, Path.Combine(root, OrganizedFolder), StringComparison.OrdinalIgnoreCase) ||
                                    FolderProtection.IsProtected(entry)) result.Skipped++;
                                else if (recursive) directories.Push(entry);
                                continue;
                            }
                            var info = new FileInfo(entry);
                            string category;
                            if (!Categories.TryGetValue(info.Extension, out category)) category = "Khác";
                            var file = new Finding { Path = entry, RelativePath = entry.Substring(prefix.Length), Size = info.Length,
                                Modified = info.LastWriteTimeUtc, Category = category, Verdict = Verdict.Keep, Reason = "Chưa có dấu hiệu cần dọn." };
                            Classify(file, info.Extension, now);
                            result.Files.Add(file);
                            if (reportProgress != null) reportProgress(result.Files.Count, null);
                        }
                        catch (IOException) { result.Unreadable++; }
                        catch (UnauthorizedAccessException) { result.Unreadable++; }
                    }
                }
                catch (IOException) { if (directory == root) throw; result.Unreadable++; }
                catch (UnauthorizedAccessException) { if (directory == root) throw; result.Unreadable++; }
            }
            if (duplicates) FindDuplicates(root, result, token, reportProgress);
            return result;
        }

        private static void Classify(Finding file, string extension, DateTime now)
        {
            TimeSpan age = now - file.Modified;
            if (Temporary.Contains(extension) && age.TotalDays >= 7)
            {
                file.Verdict = Verdict.Candidate;
                file.Reason = "Tệp tạm (.tmp hoặc .temp), không được sửa trong ít nhất 7 ngày.";
            }
            else if (Partial.Contains(extension) || Temporary.Contains(extension))
            {
                file.Verdict = Verdict.Review;
                file.Reason = "Tệp tạm mới hoặc tệp tải dở. Kiểm tra xem ứng dụng còn sử dụng không.";
            }
            else if (file.Size == 0)
            {
                file.Verdict = Verdict.Review;
                file.Reason = "Tệp rỗng (0 byte). Có thể được dùng làm tệp đánh dấu.";
            }
            else if (file.Size >= 100L * 1024 * 1024)
            {
                file.Verdict = Verdict.Review;
                file.Reason = "Tệp lớn (từ 100 MiB). Kiểm tra nội dung trước khi dọn.";
            }
            else if (age.TotalDays >= 365)
            {
                file.Verdict = Verdict.Review;
                file.Reason = "Lần sửa gần nhất cách đây ít nhất 365 ngày.";
            }
        }

        private static void FindDuplicates(string root, ScanResult result, CancellationToken token, Action<int, int?> reportProgress)
        {
            var groups = result.Files.Where(file => file.Size > 0).GroupBy(file => file.Size).Where(group => group.Count() > 1).ToList();
            int total = groups.Sum(group => group.Count());
            int processed = 0;
            if (reportProgress != null && total > 0) reportProgress(0, total);
            using (var sha = SHA256.Create())
            {
                byte[] buffer = new byte[131072];
                foreach (var sizeGroup in groups)
                {
                    var originals = new Dictionary<string, Finding>();
                    foreach (Finding file in sizeGroup.OrderByDescending(item => item.Verdict)
                        .ThenBy(item => item.RelativePath, StringComparer.OrdinalIgnoreCase))
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            VerifyFile(root, file);
                            sha.Initialize();
                            using (var stream = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                            {
                                int count;
                                while ((count = stream.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    token.ThrowIfCancellationRequested();
                                    sha.TransformBlock(buffer, 0, count, buffer, 0);
                                }
                                sha.TransformFinalBlock(buffer, 0, 0);
                                if (stream.Length != file.Size || File.GetLastWriteTimeUtc(file.Path) != file.Modified)
                                    throw new IOException("Tệp thay đổi trong lúc quét.");
                            }
                            string digest = Convert.ToBase64String(sha.Hash);
                            Finding original;
                            if (originals.TryGetValue(digest, out original))
                            {
                                original.Verdict = Verdict.Keep;
                                original.Reason = "Bản giữ lại trong nhóm tệp trùng nội dung (SHA-256).";
                                file.Verdict = Verdict.Review;
                                file.Reason = "Trùng nội dung (SHA-256). Kiểm tra vị trí của cả hai bản trước khi dọn.";
                                file.ReferencePath = original.RelativePath;
                            }
                            else originals.Add(digest, file);
                        }
                        catch (IOException) { result.Unreadable++; }
                        catch (UnauthorizedAccessException) { result.Unreadable++; }
                        finally { if (reportProgress != null) reportProgress(++processed, total); }
                    }
                }
            }
        }

        public static void VerifyFile(string root, Finding finding, string changedMessage = "Tệp đã thay đổi kể từ lần quét. Hãy quét lại.")
        {
            string prefix = Prefix(ValidateRoot(root));
            string source = Path.GetFullPath(finding.Path);
            if (!source.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Tệp nằm ngoài thư mục đã quét.");
            for (var dir = new FileInfo(source).Directory; dir != null && !String.Equals(Prefix(dir.FullName), prefix, StringComparison.OrdinalIgnoreCase); dir = dir.Parent)
            {
                if ((File.GetAttributes(dir.FullName) & Excluded) != 0)
                    throw new IOException("Thư mục chứa tệp đã thay đổi.");
            }
            var file = new FileInfo(source);
            if ((File.GetAttributes(source) & (Excluded | FileAttributes.Directory)) != 0 || file.Length != finding.Size || file.LastWriteTimeUtc != finding.Modified)
                throw new IOException(changedMessage);
        }

        internal static void EnsureDirectory(string path)
        {
            var directory = Directory.CreateDirectory(path);
            if ((File.GetAttributes(directory.FullName) & Excluded) != 0)
                throw new IOException("Thư mục đích là liên kết, thư mục ẩn hoặc thư mục hệ thống.");
        }
    }
}
