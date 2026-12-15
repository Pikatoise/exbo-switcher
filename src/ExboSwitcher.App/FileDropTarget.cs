using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.InteropServices.Marshalling;

namespace ExboSwitcher.App;

// Register with OLE directly so file drops also work when WinUI skips drag events.
[GeneratedComInterface]
[Guid("00000122-0000-0000-C000-000000000046")]
internal partial interface IDropTarget
{
    void DragEnter(nint data, uint keys, long point, ref uint effect);
    void DragOver(uint keys, long point, ref uint effect);
    void DragLeave();
    void Drop(nint data, uint keys, long point, ref uint effect);
}

[GeneratedComClass]
internal sealed partial class FileDropTarget(Func<string, bool> supported, Func<bool> ready,
    Action<bool> highlight, Action<string[]> receive) : IDropTarget
{
    private const uint Copy = 1;
    private bool acceptsFiles;

    [LibraryImport("ole32.dll")]
    private static partial int RegisterDragDrop(nint hwnd, IDropTarget target);
    [LibraryImport("ole32.dll")]
    private static partial int RevokeDragDrop(nint hwnd);
    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref Medium medium);
    [LibraryImport("shell32.dll", EntryPoint = "DragQueryFileW")]
    private static unsafe partial uint DragQueryFile(nint drop, uint index, char* name, uint size);

    public void Attach(Microsoft.UI.Xaml.Window window)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
        if (RegisterDragDrop(hwnd, this) == 0)
            window.Closed += (_, _) => RevokeDragDrop(hwnd);
    }

    public void DragEnter(nint data, uint keys, long point, ref uint effect)
    {
        acceptsFiles = ready() && (effect & Copy) != 0 && Files(data).Length > 0;
        DragOver(keys, point, ref effect);
    }

    public void DragOver(uint keys, long point, ref uint effect)
    {
        effect = acceptsFiles && ready() ? effect & Copy : 0;
        highlight(effect != 0);
    }

    public void DragLeave()
    {
        acceptsFiles = false;
        highlight(false);
    }

    public void Drop(nint data, uint keys, long point, ref uint effect)
    {
        bool accept = acceptsFiles && ready() && (effect & Copy) != 0;
        DragLeave();
        effect = 0;
        if (!accept) return;
        var paths = Files(data);
        if (paths.Length == 0) return;
        effect = Copy;
        receive(paths);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Medium
    {
        public uint Type;
        public nint Handle;
        public nint Owner;
    }

    private unsafe string[] Files(nint data)
    {
        // IDataObject::GetData, CF_HDROP in a global memory handle.
        var format = new FORMATETC { cfFormat = 15, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = TYMED.TYMED_HGLOBAL };
        var getData = (delegate* unmanaged[Stdcall]<nint, FORMATETC*, Medium*, int>)(*(nint**)data)[3];
        Medium medium;
        if (getData(data, &format, &medium) != 0) return [];
        try
        {
            if (medium.Type != (uint)TYMED.TYMED_HGLOBAL || medium.Handle == 0) return [];
            var files = new List<string>();
            uint count = DragQueryFile(medium.Handle, uint.MaxValue, null, 0);
            for (uint i = 0; i < count; i++)
            {
                uint length = DragQueryFile(medium.Handle, i, null, 0);
                if (length is 0 or > 32767) continue;
                fixed (char* buffer = new char[length + 1])
                {
                    if (DragQueryFile(medium.Handle, i, buffer, length + 1) != length) continue;
                    var path = new string(buffer, 0, (int)length);
                    if (supported(path)) files.Add(path);
                }
            }
            return files.ToArray();
        }
        finally { ReleaseStgMedium(ref medium); }
    }
}
