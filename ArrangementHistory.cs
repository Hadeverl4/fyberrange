using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace ArrangeTool
{
    public sealed class UndoResult
    {
        public int Restored;
        public readonly List<string> Errors = new List<string>();
    }

    public sealed class ArrangementHistory : IDisposable
    {
        private static readonly Regex LogName = new Regex(@"^\.arrange-([0-9]{19})\.log$", RegexOptions.CultureInvariant);
        private readonly string root;
        private readonly string output;
        private readonly Mutex mutex;
        private string logPath;
        private FileStream log;
        private bool logFailed;

        public ArrangementHistory(string path)
        {
            root = FolderProtection.ValidateSelection(path);
            output = Path.Combine(root, Cleanup.OrganizedFolder);
            byte[] key;
            using (var sha = SHA256.Create())
                key = sha.ComputeHash(Encoding.UTF8.GetBytes(root.TrimEnd('\\', '/').ToUpperInvariant()));
            mutex = new Mutex(false, @"Local\ArrangeTool-" + BitConverter.ToString(key));
            try
            {
                if (!mutex.WaitOne(0)) throw new IOException("Thư mục đang được sắp xếp hoặc hoàn tác ở cửa sổ khác.");
            }
            catch (AbandonedMutexException) { }
            catch { mutex.Dispose(); throw; }
        }

        public static bool HasUndo(string path)
        {
            try
            {
                string output = Path.Combine(FolderProtection.ValidateSelection(path), Cleanup.OrganizedFolder);
                return LatestLog(output) != null;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
        }

        public void Move(Finding file)
        {
            if (logFailed) throw new IOException("Lịch sử sắp xếp không ghi được. Hãy hoàn tác lượt vừa thực hiện trước khi thử lại.");
            if (!file.IsInRoot || !String.Equals(Path.GetFullPath(file.Path), Path.Combine(root, file.Name), StringComparison.OrdinalIgnoreCase))
                throw new IOException("Chỉ sắp xếp tệp nằm trực tiếp trong thư mục đã chọn.");

            Cleanup.VerifyFile(root, file);
            string category = Path.Combine(output, ValidateComponent(file.Category));
            string destination = Path.Combine(category, ValidateComponent(file.Name));
            Cleanup.EnsureDirectory(output);
            Cleanup.EnsureDirectory(category);
            if (Exists(destination)) throw new IOException("Đích đã có mục cùng tên. Tệp nguồn được giữ nguyên.");

            OpenLog();
            long offset = log.Position;
            try
            {
                byte[] entry = Encoding.UTF8.GetBytes(Encode(file.Name) + "|" + Encode(file.Category) + "|" +
                    file.Size.ToString(CultureInfo.InvariantCulture) + "|" + file.Modified.Ticks.ToString(CultureInfo.InvariantCulture) + "\n");
                log.Write(entry, 0, entry.Length);
                // Keep the original location on disk before the file leaves it.
                log.Flush(true);
                Cleanup.VerifyFile(root, file);
                File.Move(file.Path, destination);
            }
            catch
            {
                try
                {
                    log.SetLength(offset);
                    log.Position = offset;
                    log.Flush(true);
                }
                catch { logFailed = true; throw; }
                throw;
            }
        }

        public UndoResult UndoLatest(Action<int, int?> reportProgress = null)
        {
            var result = new UndoResult();
            string latest = LatestLog(output);
            if (latest == null) return result;
            RequireRegularFile(latest);
            string content = File.ReadAllText(latest);
            // An interrupted append is safe to ignore until its newline was written.
            int lastCompleteLine = content.LastIndexOf('\n');
            var entries = content.Substring(0, lastCompleteLine + 1).Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(ParseEntry).Reverse().ToList();
            int processed = 0;
            if (reportProgress != null) reportProgress(0, entries.Count);
            var unresolved = new List<string>();
            foreach (MoveEntry entry in entries)
            {
                try
                {
                    string original = Path.Combine(root, entry.Name);
                    string sorted = entry.File.Path;
                    bool originalExists = Exists(original);
                    if (Directory.Exists(Path.GetDirectoryName(sorted))) Cleanup.ValidateRoot(Path.GetDirectoryName(sorted));
                    if (!Exists(sorted))
                    {
                        if (originalExists)
                        {
                            Cleanup.VerifyFile(root, new Finding { Path = original, Size = entry.File.Size, Modified = entry.File.Modified },
                                "Không tìm thấy bản đã sắp xếp. Tệp ở vị trí gốc khác với tệp ghi trong lịch sử.");
                            continue;
                        }
                        throw new IOException("Không tìm thấy tệp ở vị trí đã sắp xếp hoặc vị trí gốc.");
                    }
                    if (originalExists) throw new IOException("Vị trí gốc đã có mục cùng tên. Tệp đã sắp xếp vẫn ở nguyên chỗ.");
                    Cleanup.VerifyFile(root, entry.File, "Tệp ở vị trí sắp xếp đã thay đổi kể từ lúc di chuyển.");
                    File.Move(sorted, original);
                    result.Restored++;
                }
                catch (IOException error) { KeepForRetry(entry, error, unresolved, result); }
                catch (UnauthorizedAccessException error) { KeepForRetry(entry, error, unresolved, result); }
                finally { if (reportProgress != null) reportProgress(++processed, entries.Count); }
            }
            try
            {
                if (unresolved.Count == 0) File.Delete(latest);
                else if (unresolved.Count < entries.Count) SaveRemaining(latest, unresolved);
            }
            catch (IOException error) { result.Errors.Add("Không cập nhật được lịch sử. " + error.Message); }
            catch (UnauthorizedAccessException error) { result.Errors.Add("Không cập nhật được lịch sử. " + error.Message); }
            return result;
        }

        private void OpenLog()
        {
            if (log != null) return;
            string previous = LatestLog(output);
            long ticks = DateTime.UtcNow.Ticks;
            if (previous != null)
                ticks = Math.Max(ticks, Int64.Parse(LogName.Match(Path.GetFileName(previous)).Groups[1].Value, CultureInfo.InvariantCulture) + 1);
            logPath = Path.Combine(output, ".arrange-" + ticks.ToString("D19", CultureInfo.InvariantCulture) + ".log");
            log = new FileStream(logPath, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            try { File.SetAttributes(logPath, FileAttributes.Hidden); }
            catch { logFailed = true; throw; }
        }

        private static string LatestLog(string output)
        {
            if (!Exists(output)) return null;
            Cleanup.ValidateRoot(output);
            return Directory.EnumerateFiles(output, ".arrange-*.log", SearchOption.TopDirectoryOnly)
                .Where(path => LogName.IsMatch(Path.GetFileName(path))).OrderByDescending(path => path, StringComparer.Ordinal).FirstOrDefault();
        }

        private MoveEntry ParseEntry(string line)
        {
            try
            {
                string[] parts = line.Split('|');
                if (parts.Length != 4) throw new FormatException();
                string name = ValidateComponent(Decode(parts[0]));
                string category = ValidateComponent(Decode(parts[1]));
                long size = Int64.Parse(parts[2], CultureInfo.InvariantCulture);
                if (size < 0) throw new FormatException();
                var modified = new DateTime(Int64.Parse(parts[3], CultureInfo.InvariantCulture), DateTimeKind.Utc);
                return new MoveEntry { Name = name, Line = line, File = new Finding {
                    Path = Path.Combine(output, category, name), Size = size, Modified = modified } };
            }
            catch (FormatException error) { throw InvalidLog(error); }
            catch (OverflowException error) { throw InvalidLog(error); }
            catch (ArgumentOutOfRangeException error) { throw InvalidLog(error); }
        }

        private static IOException InvalidLog(Exception error)
        {
            return new IOException("Lịch sử sắp xếp bị hỏng. Các tệp đang ở nguyên vị trí.", error);
        }

        private static void KeepForRetry(MoveEntry entry, Exception error, List<string> unresolved, UndoResult result)
        {
            unresolved.Add(entry.Line);
            result.Errors.Add(entry.Name + " — " + error.Message);
        }

        private static void SaveRemaining(string latest, List<string> unresolved)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(latest), ".arrange-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp");
            try
            {
                unresolved.Reverse();
                byte[] contents = Encoding.UTF8.GetBytes(String.Join("\n", unresolved) + "\n");
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(contents, 0, contents.Length);
                    stream.Flush(true);
                }
                File.SetAttributes(temporary, FileAttributes.Hidden);
                File.Replace(temporary, latest, null);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }

        private static string ValidateComponent(string name)
        {
            if (String.IsNullOrEmpty(name) || name.EndsWith(".", StringComparison.Ordinal) ||
                name.EndsWith(" ", StringComparison.Ordinal) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new IOException("Lịch sử hoặc tên tệp chứa đường dẫn không hợp lệ.");
            return name;
        }

        private static bool Exists(string path)
        {
            try { File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        private static void RequireRegularFile(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("Không thể dùng thư mục hoặc liên kết thay cho tệp trong lịch sử.");
        }

        private static string Encode(string value) { return Convert.ToBase64String(Encoding.UTF8.GetBytes(value)); }
        private static string Decode(string value) { return Encoding.UTF8.GetString(Convert.FromBase64String(value)); }

        public void Dispose()
        {
            try
            {
                if (log == null) return;
                bool empty = log.Length == 0;
                log.Dispose();
                if (empty) File.Delete(logPath);
            }
            finally { mutex.ReleaseMutex(); mutex.Dispose(); }
        }

        private sealed class MoveEntry
        {
            public string Name;
            public string Line;
            public Finding File;
        }
    }
}
