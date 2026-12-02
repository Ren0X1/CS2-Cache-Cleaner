using System.IO;
using System.Runtime.InteropServices;
using ComStream = System.Runtime.InteropServices.ComTypes.IStream;

namespace RnxCleaner.Core;

/// <summary>
/// Fondo de la pantalla de bloqueo con la API oficial de Windows (Windows.System.UserProfile.LockScreen),
/// llamada directamente por COM/WinRT: sin PowerShell, sin tareas y sin tocar directivas.
/// </summary>
public static class LockScreen
{
    private static readonly Guid IID_ILockScreenStatics = new("3EE9D3AD-B607-40AE-B426-7631D9821269");
    private static readonly Guid IID_IRandomAccessStream = new("905A0FE1-BC53-11DF-8C49-001E4FC686DA");
    private static readonly Guid IID_IAsyncInfo = new("00000036-0000-0000-C000-000000000046");
    private static readonly Guid IID_IStream = new("0000000C-0000-0000-C000-000000000046");

    [DllImport("combase.dll", PreserveSig = true)] private static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
    [DllImport("combase.dll", CharSet = CharSet.Unicode, PreserveSig = true)] private static extern int WindowsCreateString(string s, int len, out IntPtr hstring);
    [DllImport("combase.dll", PreserveSig = true)] private static extern int WindowsDeleteString(IntPtr hstring);
    [DllImport("combase.dll", PreserveSig = true)] private static extern int RoInitialize(int type);
    [DllImport("shcore.dll", CharSet = CharSet.Unicode, PreserveSig = true)] private static extern int CreateRandomAccessStreamOnFile(string path, int mode, ref Guid riid, out IntPtr stream);
    [DllImport("shcore.dll", PreserveSig = true)] private static extern int CreateStreamOverRandomAccessStream(IntPtr ras, ref Guid riid, out IntPtr stream);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetStreamFn(IntPtr self, out IntPtr stream);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetStreamFn(IntPtr self, IntPtr stream, out IntPtr action);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetIntFn(IntPtr self, out int value);

    private static T Slot<T>(IntPtr obj, int index) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size));

    private static IntPtr Statics()
    {
        const string cls = "Windows.System.UserProfile.LockScreen";
        Check(WindowsCreateString(cls, cls.Length, out var h), "WindowsCreateString");
        try
        {
            var iid = IID_ILockScreenStatics;
            Check(RoGetActivationFactory(h, ref iid, out var f), "RoGetActivationFactory");
            return f;
        }
        finally { WindowsDeleteString(h); }
    }

    private static void Check(int hr, string what)
    {
        if (hr < 0) throw new InvalidOperationException($"{what}: 0x{hr:X8}", Marshal.GetExceptionForHR(hr));
    }

    /// <summary>Pone una imagen (jpg/png) como fondo de la pantalla de bloqueo. Windows guarda su propia copia.</summary>
    public static async Task SetAsync(string file, CancellationToken ct = default)
    {
        if (!File.Exists(file)) throw new FileNotFoundException(file);
        await Task.Run(async () =>
        {
            RoInitialize(1);   // MTA; si ya estaba iniciado devuelve S_FALSE o RPC_E_CHANGED_MODE, ambos valen
            IntPtr statics = IntPtr.Zero, stream = IntPtr.Zero, action = IntPtr.Zero, info = IntPtr.Zero;
            try
            {
                statics = Statics();
                var iid = IID_IRandomAccessStream;
                Check(CreateRandomAccessStreamOnFile(Path.GetFullPath(file), 0 /* lectura */, ref iid, out stream), "CreateRandomAccessStreamOnFile");
                Check(Slot<SetStreamFn>(statics, 9)(statics, stream, out action), "SetImageStreamAsync");   // ILockScreenStatics::SetImageStreamAsync
                var ia = IID_IAsyncInfo;
                Check(Marshal.QueryInterface(action, ref ia, out info), "IAsyncInfo");
                var status = Slot<GetIntFn>(info, 7);      // IAsyncInfo::get_Status
                var end = DateTime.Now.AddSeconds(30);
                while (true)
                {
                    Check(status(info, out var st), "get_Status");
                    if (st == 1) break;                    // Completed
                    if (st == 2) throw new OperationCanceledException();
                    if (st == 3)                           // Error
                    {
                        Slot<GetIntFn>(info, 8)(info, out var err);
                        Check(err, "SetImageStreamAsync");
                        throw new InvalidOperationException("SetImageStreamAsync");
                    }
                    if (DateTime.Now > end) throw new TimeoutException();
                    await Task.Delay(100, ct);
                }
            }
            finally
            {
                foreach (var p in new[] { info, action, stream, statics }) if (p != IntPtr.Zero) Marshal.Release(p);
            }
        }, ct);
    }

    /// <summary>Copia la imagen actual de la pantalla de bloqueo a un archivo (para poder devolverla).</summary>
    public static bool SaveCurrent(string file)
    {
        RoInitialize(1);
        IntPtr statics = IntPtr.Zero, ras = IntPtr.Zero, ist = IntPtr.Zero;
        try
        {
            statics = Statics();
            Check(Slot<GetStreamFn>(statics, 7)(statics, out ras), "GetImageStream");   // ILockScreenStatics::GetImageStream
            if (ras == IntPtr.Zero) return false;
            var iid = IID_IStream;
            Check(CreateStreamOverRandomAccessStream(ras, ref iid, out ist), "CreateStreamOverRandomAccessStream");
            var s = (ComStream)Marshal.GetObjectForIUnknown(ist);
            using var fs = File.Create(file);
            var buf = new byte[81920];
            var readPtr = Marshal.AllocHGlobal(4);
            try
            {
                while (true)
                {
                    s.Read(buf, buf.Length, readPtr);
                    int n = Marshal.ReadInt32(readPtr);
                    if (n <= 0) break;
                    fs.Write(buf, 0, n);
                }
            }
            finally { Marshal.FreeHGlobal(readPtr); Marshal.ReleaseComObject(s); }
            return fs.Length > 0;
        }
        finally
        {
            foreach (var p in new[] { ist, ras, statics }) if (p != IntPtr.Zero) Marshal.Release(p);
        }
    }
}
