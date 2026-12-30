using System.Runtime.InteropServices;
using System.Text;

namespace TheNetGuy.Core.Interop;

/// <summary>
/// Detects whether the current process is running with MSIX / Microsoft Store package identity
/// using Win32 GetCurrentPackageFullName (kernel32.dll).
/// </summary>
public static class PackageIdentityNative
{
    public const int ERROR_SUCCESS = 0;
    public const int ERROR_INSUFFICIENT_BUFFER = 122;
    public const int APPMODEL_ERROR_NO_PACKAGE = 15700;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = false)]
    private static extern int GetCurrentPackageFullName(ref int packageFullNameLength, StringBuilder? packageFullName);

    public static bool EvaluatePackagedStatus(int win32Error)
        => win32Error == ERROR_SUCCESS || win32Error == ERROR_INSUFFICIENT_BUFFER;

    public static bool IsRunningAsPackagedMsix()
    {
        try
        {
            int length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            return EvaluatePackagedStatus(result);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    public static bool TryGetCurrentPackageFullName(out string? packageFullName)
    {
        packageFullName = null;
        try
        {
            int length = 0;
            int result = GetCurrentPackageFullName(ref length, null);
            if (result != ERROR_INSUFFICIENT_BUFFER || length <= 0)
                return false;

            var sb = new StringBuilder(length);
            result = GetCurrentPackageFullName(ref length, sb);
            if (result != ERROR_SUCCESS)
                return false;

            packageFullName = sb.ToString();
            return !string.IsNullOrEmpty(packageFullName);
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }
}
