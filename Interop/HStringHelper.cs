using System.Runtime.InteropServices;

namespace CloudDesktopSwitch.Interop;

/// <summary>
/// Helper for creating and reading WinRT HString values,
/// needed because .NET 8 COM interop doesn't marshal HString automatically.
/// </summary>
internal static class HStringHelper
{
    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int WindowsCreateString(
        [MarshalAs(UnmanagedType.LPWStr)] string sourceString,
        int length,
        out IntPtr hstring);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern IntPtr WindowsGetStringRawBuffer(IntPtr hstring, out uint length);

    /// <summary>Creates an HString from a managed string. Caller must call Delete().</summary>
    public static IntPtr Create(string value)
    {
        if (string.IsNullOrEmpty(value))
            return IntPtr.Zero;

        int hr = WindowsCreateString(value, value.Length, out var hstring);
        Marshal.ThrowExceptionForHR(hr);
        return hstring;
    }

    /// <summary>Reads a string from an HString pointer and deletes it.</summary>
    public static string Read(IntPtr hstring)
    {
        if (hstring == IntPtr.Zero)
            return string.Empty;

        try
        {
            var buffer = WindowsGetStringRawBuffer(hstring, out uint length);
            return length > 0 ? Marshal.PtrToStringUni(buffer, (int)length) ?? string.Empty : string.Empty;
        }
        finally
        {
            WindowsDeleteString(hstring);
        }
    }

    /// <summary>Deletes an HString.</summary>
    public static void Delete(IntPtr hstring)
    {
        if (hstring != IntPtr.Zero)
            WindowsDeleteString(hstring);
    }
}
