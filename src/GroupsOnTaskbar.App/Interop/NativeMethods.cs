using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Windows.Graphics;

namespace GroupsOnTaskbar.App.Interop;

public static class NativeMethods
{
    internal const string ShellLinkClsid =
        "00021401-0000-0000-C000-000000000046";
    internal static readonly PROPERTYKEY PKEY_AppUserModel_ID = new(
        new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        5);

    public static void SetCurrentProcessExplicitAppUserModelId(
        string appUserModelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appUserModelId);

        var hresult = SetCurrentProcessExplicitAppUserModelID(appUserModelId);
        if (hresult != 0)
        {
            throw new Win32Exception(hresult);
        }
    }

    public static PointInt32 GetCursorPosition()
    {
        if (!GetCursorPos(out var point))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        return new PointInt32(point.X, point.Y);
    }

    internal static object CreateShellLink()
    {
        var shellLinkType = Type.GetTypeFromCLSID(new Guid(ShellLinkClsid))
            ?? throw new COMException(
                "The Windows Shell Link class is unavailable.");
        return Activator.CreateInstance(shellLinkType)
            ?? throw new COMException(
                "Windows could not create a Shell Link instance.");
    }

    internal static void ThrowIfFailed(int hresult, string operation)
    {
        if (hresult >= 0)
        {
            return;
        }

        throw Marshal.GetExceptionForHR(hresult)
            ?? new COMException(
                $"{operation} failed.",
                hresult);
    }

    internal static PROPVARIANT CreateStringPropVariant(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new PROPVARIANT
        {
            Vt = VtLpWStr,
            Data = Marshal.StringToCoTaskMemUni(value)
        };
    }

    internal static string? GetString(PROPVARIANT value)
    {
        return value.Vt switch
        {
            VtEmpty => null,
            VtLpWStr => Marshal.PtrToStringUni(value.Data),
            VtBStr => Marshal.PtrToStringBSTR(value.Data),
            _ => throw new COMException(
                $"The Shell Link property has unsupported type {value.Vt}.")
        };
    }

    internal static void ClearPropVariant(ref PROPVARIANT value)
    {
        _ = PropVariantClear(ref value);
    }

    internal static void ReleaseComObject(object? value)
    {
        if (value is not null
            && Marshal.IsComObject(value))
        {
            _ = Marshal.FinalReleaseComObject(value);
        }
    }

    private const ushort VtEmpty = 0;
    private const ushort VtBStr = 8;
    private const ushort VtLpWStr = 31;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport(
        "shell32.dll",
        CharSet = CharSet.Unicode,
        ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(
        string appUserModelId);

    [DllImport("ole32.dll", PreserveSig = true)]
    private static extern int PropVariantClear(ref PROPVARIANT value);

    [DllImport(
        "gdi32.dll",
        EntryPoint = "GetObjectW",
        ExactSpelling = true,
        SetLastError = true)]
    internal static extern int GetObjectW(
        IntPtr objectHandle,
        int bufferSize,
        out BITMAP bitmap);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;

        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAP
    {
        public int bmType;

        public int bmWidth;

        public int bmHeight;

        public int bmWidthBytes;

        public ushort bmPlanes;

        public ushort bmBitsPixel;

        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    internal struct PROPERTYKEY
    {
        public Guid FormatId;

        public uint PropertyId;

        public PROPERTYKEY(Guid formatId, uint propertyId)
        {
            FormatId = formatId;
            PropertyId = propertyId;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PROPVARIANT
    {
        public ushort Vt;

        public ushort Reserved1;

        public ushort Reserved2;

        public ushort Reserved3;

        public IntPtr Data;

        public IntPtr Padding;
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IShellLinkW
    {
        [PreserveSig]
        int GetPath(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file,
            int fileCapacity,
            IntPtr findData,
            uint flags);

        [PreserveSig]
        int GetIDList(out IntPtr idList);

        [PreserveSig]
        int SetIDList(IntPtr idList);

        [PreserveSig]
        int GetDescription(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder description,
            int descriptionCapacity);

        [PreserveSig]
        int SetDescription(
            [MarshalAs(UnmanagedType.LPWStr)] string description);

        [PreserveSig]
        int GetWorkingDirectory(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder directory,
            int directoryCapacity);

        [PreserveSig]
        int SetWorkingDirectory(
            [MarshalAs(UnmanagedType.LPWStr)] string directory);

        [PreserveSig]
        int GetArguments(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder arguments,
            int argumentsCapacity);

        [PreserveSig]
        int SetArguments(
            [MarshalAs(UnmanagedType.LPWStr)] string arguments);

        [PreserveSig]
        int GetHotkey(out ushort hotkey);

        [PreserveSig]
        int SetHotkey(ushort hotkey);

        [PreserveSig]
        int GetShowCmd(out int showCommand);

        [PreserveSig]
        int SetShowCmd(int showCommand);

        [PreserveSig]
        int GetIconLocation(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder iconPath,
            int iconPathCapacity,
            out int iconIndex);

        [PreserveSig]
        int SetIconLocation(
            [MarshalAs(UnmanagedType.LPWStr)] string iconPath,
            int iconIndex);

        [PreserveSig]
        int SetRelativePath(
            [MarshalAs(UnmanagedType.LPWStr)] string relativePath,
            uint reserved);

        [PreserveSig]
        int Resolve(IntPtr windowHandle, uint flags);

        [PreserveSig]
        int SetPath(
            [MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [ComImport]
    [Guid("0000010B-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPersistFile
    {
        [PreserveSig]
        int GetClassID(out Guid classId);

        [PreserveSig]
        int IsDirty();

        [PreserveSig]
        int Load(
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            uint storageMode);

        [PreserveSig]
        int Save(
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            [MarshalAs(UnmanagedType.Bool)] bool remember);

        [PreserveSig]
        int SaveCompleted(
            [MarshalAs(UnmanagedType.LPWStr)] string fileName);

        [PreserveSig]
        int GetCurFile(
            [MarshalAs(UnmanagedType.LPWStr)] out string fileName);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint propertyCount);

        [PreserveSig]
        int GetAt(uint propertyIndex, out PROPERTYKEY key);

        [PreserveSig]
        int GetValue(
            ref PROPERTYKEY key,
            out PROPVARIANT value);

        [PreserveSig]
        int SetValue(
            ref PROPERTYKEY key,
            ref PROPVARIANT value);

        [PreserveSig]
        int Commit();
    }
}
