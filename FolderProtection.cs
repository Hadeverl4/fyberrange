using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ArrangeTool
{
    public static class FolderProtection
    {
        private static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
        private static readonly HashSet<string> SystemFolders = new HashSet<string>(new[] {
            "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData", "System Volume Information",
            "$Recycle.Bin", "$WINDOWS.~BT", "$WINDOWS.~WS", "$WinREAgent", "Boot", "EFI", "Recovery",
            "WindowsApps", "ModifiableWindowsApps", "WpSystem", "WUDownloadCache", "XboxGames", "Documents and Settings"
        }, PathComparer);
        private static readonly HashSet<string> ApplicationFolders = new HashSet<string>(new[] { ".git", ".venv", "venv", "node_modules" }, PathComparer);
        private static readonly Dictionary<string, string> KnownFolders = GetKnownFolders();
        private static readonly string Profile = KnownPath(Environment.SpecialFolder.UserProfile);

        public static string ValidateSelection(string path)
        {
            string requested = Path.GetFullPath(path);
            DenyIfProtected(requested);
            string validated = Cleanup.ValidateRoot(requested);
            string resolved = ResolvePath(validated);
            DenyIfProtected(resolved);
            return Cleanup.ValidateRoot(resolved);
        }

        internal static bool IsProtected(string fullPath) { return ProtectedReason(fullPath) != null; }

        private static void DenyIfProtected(string path)
        {
            string reason = ProtectedReason(path);
            if (reason != null)
                throw new IOException("Thư mục được bảo vệ: " + reason + ".\r\n\r\nHãy chọn một thư mục dữ liệu như Downloads hoặc Documents để sắp xếp.");
        }

        private static string ProtectedReason(string fullPath)
        {
            string volume = Path.GetPathRoot(fullPath);
            string path = fullPath.TrimEnd('\\', '/');
            string relative = fullPath.Substring(volume.Length).TrimEnd('\\', '/');
            if (relative.Length == 0) return "gốc của ổ đĩa hoặc thư mục chia sẻ";

            foreach (var known in KnownFolders)
            {
                if (PathComparer.Equals(path, known.Key) || path.StartsWith(known.Key + "\\", StringComparison.OrdinalIgnoreCase))
                    return known.Value;
            }
            if (PathComparer.Equals(path, Profile)) return "thư mục hồ sơ người dùng Windows";

            string[] parts = relative.Split('\\', '/');
            if (SystemFolders.Contains(parts[0])) return parts[0] + " là vùng hệ thống hoặc ứng dụng";
            if (PathComparer.Equals(parts[0], "Users"))
            {
                if (parts.Length <= 2 || PathComparer.Equals(parts[1], "Default") || PathComparer.Equals(parts[1], "Default User"))
                    return "thư mục hồ sơ người dùng Windows";
                if (PathComparer.Equals(parts[2], "AppData")) return "AppData chứa dữ liệu và cấu hình ứng dụng";
            }
            foreach (string part in parts)
            {
                if (ApplicationFolders.Contains(part)) return part + " chứa thành phần nội bộ của dự án hoặc ứng dụng";
            }
            return null;
        }

        private static Dictionary<string, string> GetKnownFolders()
        {
            var folders = new Dictionary<string, string>(PathComparer);
            AddKnown(folders, KnownPath(Environment.SpecialFolder.Windows), "Windows chứa các tệp của hệ điều hành");
            AddKnown(folders, KnownPath(Environment.SpecialFolder.System), "System32 chứa các tệp của hệ điều hành");
            AddKnown(folders, KnownPath(Environment.SpecialFolder.ProgramFiles), "Program Files chứa các ứng dụng đã cài");
            AddKnown(folders, KnownPath(Environment.SpecialFolder.ProgramFilesX86), "Program Files (x86) chứa các ứng dụng đã cài");
            AddKnown(folders, Environment.GetEnvironmentVariable("ProgramW6432"), "Program Files chứa các ứng dụng đã cài");
            AddKnown(folders, KnownPath(Environment.SpecialFolder.CommonApplicationData), "ProgramData chứa dữ liệu chung của ứng dụng");
            string profile = KnownPath(Environment.SpecialFolder.UserProfile);
            if (profile.Length > 0) AddKnown(folders, Path.Combine(profile, "AppData"), "AppData chứa dữ liệu và cấu hình ứng dụng");
            AddKnown(folders, KnownPath(Environment.SpecialFolder.ApplicationData), "AppData chứa dữ liệu và cấu hình ứng dụng");
            AddKnown(folders, KnownPath(Environment.SpecialFolder.LocalApplicationData), "AppData chứa dữ liệu và cấu hình ứng dụng");
            return folders;
        }

        private static string KnownPath(Environment.SpecialFolder folder)
        {
            return Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify).TrimEnd('\\', '/');
        }

        private static void AddKnown(Dictionary<string, string> folders, string path, string reason)
        {
            if (!String.IsNullOrEmpty(path)) folders[Path.GetFullPath(path).TrimEnd('\\', '/')] = reason;
        }

        // Resolve alternate spellings, including short NTFS names, before checking the actual folder.
        private static string ResolvePath(string path)
        {
            const uint openExisting = 3;
            const uint directoryHandle = 0x02000000;
            using (SafeFileHandle handle = CreateFile(path, 0, FileShare.Read | FileShare.Write | FileShare.Delete, IntPtr.Zero,
                openExisting, directoryHandle, IntPtr.Zero))
            {
                if (handle.IsInvalid) throw ResolveError();
                var buffer = new StringBuilder(512);
                uint written = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
                if (written >= buffer.Capacity)
                {
                    buffer.EnsureCapacity(checked((int)written + 1));
                    written = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, 0);
                }
                if (written == 0 || written >= buffer.Capacity) throw ResolveError();
                string resolved = buffer.ToString();
                if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + resolved.Substring(8);
                if (resolved.StartsWith(@"\\?\", StringComparison.Ordinal)) return resolved.Substring(4);
                return resolved;
            }
        }

        private static IOException ResolveError()
        {
            return new IOException("Không xác minh được đường dẫn thật của thư mục. Hãy chọn một thư mục dữ liệu khác.",
                new Win32Exception(Marshal.GetLastWin32Error()));
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string path, uint access, FileShare share, IntPtr security,
            uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint length, uint flags);
    }
}
