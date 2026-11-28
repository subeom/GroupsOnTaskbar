using System.Runtime.InteropServices;
using System.Text;

namespace GroupsOnTaskbar.App.Interop;

internal static class NativeMethods
{
    private static int _shellLinkCreationCount;

    internal static readonly PROPERTYKEY PKEY_AppUserModel_ID =
        new(Guid.Empty, 0);

    internal static int ShellLinkCreationCount
        => Volatile.Read(ref _shellLinkCreationCount);

    internal static void ResetShellLinkCreationCount()
        => Interlocked.Exchange(ref _shellLinkCreationCount, 0);

    internal static object CreateShellLink()
    {
        Interlocked.Increment(ref _shellLinkCreationCount);
        throw new COMException("The portable test cannot create a Shell Link.");
    }

    internal static void ReleaseComObject(object? value)
    {
    }

    internal static void ThrowIfFailed(int hresult, string operation)
    {
        if (hresult < 0)
        {
            throw new COMException($"{operation} failed.", hresult);
        }
    }

    internal static PROPVARIANT CreateStringPropVariant(string value)
        => new();

    internal static void ClearPropVariant(ref PROPVARIANT value)
    {
    }

    internal static string? GetString(PROPVARIANT value)
        => null;

    internal struct PROPERTYKEY
    {
        internal PROPERTYKEY(Guid formatId, uint propertyId)
        {
            FormatId = formatId;
            PropertyId = propertyId;
        }

        internal Guid FormatId;

        internal uint PropertyId;
    }

    internal struct PROPVARIANT
    {
    }

    internal interface IShellLinkW
    {
        int GetPath(
            StringBuilder file,
            int fileCapacity,
            IntPtr findData,
            uint flags);

        int GetDescription(
            StringBuilder description,
            int descriptionCapacity);

        int SetDescription(string description);

        int GetWorkingDirectory(
            StringBuilder directory,
            int directoryCapacity);

        int SetWorkingDirectory(string directory);

        int GetArguments(
            StringBuilder arguments,
            int argumentsCapacity);

        int SetArguments(string arguments);

        int GetIconLocation(
            StringBuilder iconPath,
            int iconPathCapacity,
            out int iconIndex);

        int SetIconLocation(string iconPath, int iconIndex);

        int SetPath(string path);
    }

    internal interface IPersistFile
    {
        int Load(string fileName, uint storageMode);

        int Save(string fileName, bool remember);
    }

    internal interface IPropertyStore
    {
        int GetValue(
            ref PROPERTYKEY key,
            out PROPVARIANT value);

        int SetValue(
            ref PROPERTYKEY key,
            ref PROPVARIANT value);

        int Commit();
    }
}
