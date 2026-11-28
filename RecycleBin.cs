using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ArrangeTool
{
    public static class RecycleBin
    {
        private const uint Silent = 0x0004;
        private const uint NoConfirmation = 0x0010;
        private const uint NoErrorUi = 0x0400;
        private const uint WarnBeforePermanentDelete = 0x4000;
        private const uint RecycleOnDelete = 0x00080000;
        private const uint EarlyFailure = 0x00100000;
        private const uint AddUndoRecord = 0x20000000;
        private const uint RecycleIfPossible = 0x80;

        public static void Send(string root, Finding file, IntPtr owner)
        {
            root = FolderProtection.ValidateSelection(root);
            Cleanup.VerifyFile(root, file);
            string directory = Path.GetDirectoryName(file.Path);
            if (!String.Equals(directory, root, StringComparison.OrdinalIgnoreCase)) FolderProtection.ValidateSelection(directory);
            string drive = Path.GetPathRoot(file.Path);
            if (drive.StartsWith(@"\\") || new DriveInfo(drive).DriveType != DriveType.Fixed)
                throw new IOException("Chỉ chuyển vào Thùng rác từ ổ đĩa cục bộ cố định.");

            IFileOperation operation = null;
            IShellItem item = null;
            var sink = new DeleteProgress();
            try
            {
                operation = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09")));
                Guid shellItem = typeof(IShellItem).GUID;
                Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(file.Path, IntPtr.Zero, ref shellItem, out item));
                operation.SetOwnerWindow(owner);
                operation.SetOperationFlags(RecycleOnDelete | WarnBeforePermanentDelete | NoErrorUi | EarlyFailure |
                    AddUndoRecord | NoConfirmation | Silent);
                operation.DeleteItem(item, sink);
                operation.PerformOperations();
                if (operation.GetAnyOperationsAborted() || !sink.Recycled)
                    throw new IOException("Windows không xác nhận tệp đã vào Thùng rác.");
            }
            finally
            {
                if (item != null) Marshal.ReleaseComObject(item);
                if (operation != null) Marshal.ReleaseComObject(operation);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid,
            out IShellItem item);

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem { }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            uint Advise(IntPtr sink);
            void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
            void SetProgressDialog(IntPtr dialog);
            void SetProperties(IntPtr properties);
            void SetOwnerWindow(IntPtr owner);
            void ApplyPropertiesToItem(IntPtr item);
            void ApplyPropertiesToItems(IntPtr items);
            void RenameItem(IntPtr item, IntPtr name, IntPtr sink);
            void RenameItems(IntPtr items, IntPtr name);
            void MoveItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
            void MoveItems(IntPtr items, IntPtr folder);
            void CopyItem(IntPtr item, IntPtr folder, IntPtr name, IntPtr sink);
            void CopyItems(IntPtr items, IntPtr folder);
            void DeleteItem(IShellItem item, [MarshalAs(UnmanagedType.Interface)] IFileOperationProgressSink sink);
            void DeleteItems(IntPtr items);
            void NewItem(IntPtr folder, uint attributes, IntPtr name, IntPtr template, IntPtr sink);
            void PerformOperations();
            [return: MarshalAs(UnmanagedType.Bool)] bool GetAnyOperationsAborted();
        }

        [ComVisible(true), Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IFileOperationProgressSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int result);
            [PreserveSig] int PreRenameItem(uint flags, IntPtr item, IntPtr name);
            [PreserveSig] int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr newItem);
            [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
            [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr newItem);
            [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name);
            [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr newItem);
            [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
            [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr newItem);
            [PreserveSig] int PreNewItem(uint flags, IntPtr folder, IntPtr name);
            [PreserveSig] int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr newItem);
            [PreserveSig] int UpdateProgress(uint total, uint done);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        public sealed class DeleteProgress : IFileOperationProgressSink
        {
            public bool Recycled { get; private set; }
            public int PreDeleteItem(uint flags, IntPtr item)
            {
                return (flags & RecycleIfPossible) != 0 ? 0 : unchecked((int)0x80004004);
            }
            public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr newItem)
            {
                Recycled = result >= 0 && newItem != IntPtr.Zero;
                return 0;
            }
            public int StartOperations() { return 0; }
            public int FinishOperations(int result) { return 0; }
            public int PreRenameItem(uint flags, IntPtr item, IntPtr name) { return 0; }
            public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr newItem) { return 0; }
            public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { return 0; }
            public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr newItem) { return 0; }
            public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name) { return 0; }
            public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, IntPtr name, int result, IntPtr newItem) { return 0; }
            public int PreNewItem(uint flags, IntPtr folder, IntPtr name) { return 0; }
            public int PostNewItem(uint flags, IntPtr folder, IntPtr name, IntPtr template, uint attributes, int result, IntPtr newItem) { return 0; }
            public int UpdateProgress(uint total, uint done) { return 0; }
            public int ResetTimer() { return 0; }
            public int PauseTimer() { return 0; }
            public int ResumeTimer() { return 0; }
        }
    }
}
