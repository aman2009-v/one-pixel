using System.Runtime.InteropServices;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using WinRT;

namespace Jpixel;

internal sealed partial class Island
{
    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow(IntPtr window, in Guid iid);
        void ShowShareUIForWindow(IntPtr window);
    }

    DataTransferManager? sharing;
    StorageFile? shareFile;
    bool preparingShare;

    async void ShareToPhone(string path)
    {
        if (preparingShare) return;
        if (!File.Exists(path))
        {
            MessageBox.Show(this, "Select an existing file to share.");
            return;
        }
        preparingShare = true;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            if (shuttingDown) return;
            var interop = DataTransferManager.As<IDataTransferManagerInterop>();
            if (sharing is null)
            {
                var iid = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");
                var pointer = interop.GetForWindow(Handle, iid);
                try { sharing = MarshalInterface<DataTransferManager>.FromAbi(pointer); }
                finally { if (pointer != IntPtr.Zero) Marshal.Release(pointer); }
                sharing.DataRequested += SupplySharedFile;
            }
            shareFile = file;
            interop.ShowShareUIForWindow(Handle);
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MessageBox.Show(this, "Windows Share could not open this file. " + ex.Message);
        }
        finally { preparingShare = false; }
    }

    void SupplySharedFile(DataTransferManager sender, DataRequestedEventArgs args)
    {
        if (shareFile is not { } file) return;
        args.Request.Data.Properties.Title = file.Name;
        args.Request.Data.SetStorageItems([file], true);
    }
}
