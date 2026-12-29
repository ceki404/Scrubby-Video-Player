using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using FramePlayer.Core;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace FramePlayer.Ui;

/// Dropping files on the video. WPF's own drop handling only covers the parts WPF draws, so the video's child
/// window gets this one.
sealed class VideoDrop(Action<string> dropped) : VideoDrop.IDropTarget
{
    const int Copy = 1;

    string? _file;

    /// The first dropped file if it is a video, else null.
    public static string? VideoIn(IDataObject data) =>
        data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files && VideoFiles.IsVideo(files[0]) && !Directory.Exists(files[0]) ? files[0] : null;

    public void AttachTo(IntPtr hwnd) => Marshal.ThrowExceptionForHR(RegisterDragDrop(hwnd, this));
    public static void Detach(IntPtr hwnd) => RevokeDragDrop(hwnd);

    int IDropTarget.DragEnter(ComData data, int keys, long point, ref int effect)
    {
        _file = VideoIn(new DataObject(data));
        return Answer(ref effect);
    }

    int IDropTarget.DragOver(int keys, long point, ref int effect) => Answer(ref effect);

    int IDropTarget.DragLeave() { _file = null; return 0; }

    int IDropTarget.Drop(ComData data, int keys, long point, ref int effect)
    {
        _file = VideoIn(new DataObject(data));
        Answer(ref effect);
        if (_file != null) dropped(_file);
        _file = null;
        return 0;
    }

    int Answer(ref int effect) { effect = _file != null ? effect & Copy : 0; return 0; }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IDropTarget
    {
        [PreserveSig] int DragEnter(ComData data, int keys, long point, ref int effect);
        [PreserveSig] int DragOver(int keys, long point, ref int effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(ComData data, int keys, long point, ref int effect);
    }

    [DllImport("ole32.dll")] static extern int RegisterDragDrop(IntPtr hwnd, IDropTarget target);
    [DllImport("ole32.dll")] static extern int RevokeDragDrop(IntPtr hwnd);
}
