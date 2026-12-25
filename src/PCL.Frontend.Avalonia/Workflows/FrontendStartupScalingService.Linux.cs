using System.Buffers.Binary;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PCL.Frontend.Avalonia.Workflows;

internal readonly record struct LinuxX11ScaleProbeResult(
    double? XrdbScaleFactor,
    double? XSettingsScaleFactor);

internal static partial class FrontendStartupScalingService
{
    public const string QtScaleFactorEnvironmentVariable = "QT_SCALE_FACTOR";
    public const string QtScreenScaleFactorsEnvironmentVariable = "QT_SCREEN_SCALE_FACTORS";
    public const string IgnoreQtScreenScaleEnvironmentVariable = "AVALONIA_SCREEN_SCALE_IGNORE_QT";
    public const string UsePhysicalDpiEnvironmentVariable = "AVALONIA_USE_PHYSICAL_DPI";
    public const string GdkScaleEnvironmentVariable = "GDK_SCALE";
    public const string GdkDpiScaleEnvironmentVariable = "GDK_DPI_SCALE";
    private const double StandardX11Dpi = 96d;
    private const double XSettingsDpiScaleUnit = 1024d;
    private const double MinimumPlatformScaleFactor = 0.5d;
    private const double MaximumPlatformScaleFactor = 4d;
    private const double ScaleEpsilon = 0.01d;

    internal static LinuxX11ScaleProbeResult? ProbeLinuxX11Scale()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DISPLAY")))
        {
            return null;
        }

        return NativeX11ScaleProbe.TryProbe();
    }

    internal static double? ParseXrdbXftDpiScale(string? resourceManagerText)
    {
        if (string.IsNullOrWhiteSpace(resourceManagerText))
        {
            return null;
        }

        double? detectedScale = null;
        var span = resourceManagerText.AsSpan();
        while (!span.IsEmpty)
        {
            var newlineIndex = span.IndexOf('\n');
            ReadOnlySpan<char> line;
            if (newlineIndex >= 0)
            {
                line = span[..newlineIndex];
                span = span[(newlineIndex + 1)..];
            }
            else
            {
                line = span;
                span = ReadOnlySpan<char>.Empty;
            }

            line = line.Trim();
            if (line.IsEmpty || line[0] == '!')
            {
                continue;
            }

            var colonIndex = line.IndexOf(':');
            if (colonIndex <= 0)
            {
                continue;
            }

            var key = line[..colonIndex].Trim();
            if (!key.Equals("Xft.dpi", StringComparison.Ordinal))
            {
                continue;
            }

            var value = line[(colonIndex + 1)..].Trim();
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var dpi)
                && double.IsFinite(dpi)
                && dpi > 0d)
            {
                detectedScale = dpi / StandardX11Dpi;
            }
        }

        return detectedScale;
    }

    internal static double? ParseXSettingsScale(ReadOnlySpan<byte> payload)
    {
        // freedesktop.org XSETTINGS 0.5 binary layout:
        // byte order ('l' or 'B'), 3 bytes padding, uint32 serial, uint32 n_settings.
        if (payload.Length < 12)
        {
            return null;
        }

        bool isLittleEndian;
        if (payload[0] == (byte)'l')
        {
            isLittleEndian = true;
        }
        else if (payload[0] == (byte)'B')
        {
            isLittleEndian = false;
        }
        else
        {
            return null;
        }

        var settingCount = ReadUInt32(payload.Slice(8, 4), isLittleEndian);
        var offset = 12;

        double? xftDpiScale = null;
        int? gdkWindowScalingFactor = null;

        for (uint i = 0; i < settingCount; i++)
        {
            if (offset + 4 > payload.Length)
            {
                break;
            }

            var settingType = payload[offset];
            var nameLength = ReadUInt16(payload.Slice(offset + 2, 2), isLittleEndian);
            offset += 4;

            var namePadding = (4 - (nameLength % 4)) % 4;
            if (offset + nameLength + namePadding + 4 > payload.Length)
            {
                break;
            }

            var name = Encoding.ASCII.GetString(payload.Slice(offset, nameLength));
            offset += nameLength + namePadding;

            // Skip last-change-serial (uint32).
            offset += 4;

            switch (settingType)
            {
                case 0: // XSettingsTypeInteger
                    if (offset + 4 > payload.Length)
                    {
                        return ResolveXSettingsScale(xftDpiScale, gdkWindowScalingFactor);
                    }

                    var intValue = ReadInt32(payload.Slice(offset, 4), isLittleEndian);
                    offset += 4;

                    if (name == "Xft/DPI" && intValue > 0)
                    {
                        xftDpiScale = intValue / (XSettingsDpiScaleUnit * StandardX11Dpi);
                    }
                    else if (name == "Gdk/WindowScalingFactor" && intValue > 0)
                    {
                        gdkWindowScalingFactor = intValue;
                    }

                    break;

                case 1: // XSettingsTypeString
                    if (offset + 4 > payload.Length)
                    {
                        return ResolveXSettingsScale(xftDpiScale, gdkWindowScalingFactor);
                    }

                    var stringLength = ReadUInt32(payload.Slice(offset, 4), isLittleEndian);
                    offset += 4;

                    var stringPadding = (4u - (stringLength % 4u)) % 4u;
                    var totalStringBytes = (ulong)stringLength + stringPadding;
                    if (totalStringBytes > (ulong)(payload.Length - offset))
                    {
                        return ResolveXSettingsScale(xftDpiScale, gdkWindowScalingFactor);
                    }

                    offset += (int)totalStringBytes;
                    break;

                case 2: // XSettingsTypeColor (4 x uint16)
                    if (offset + 8 > payload.Length)
                    {
                        return ResolveXSettingsScale(xftDpiScale, gdkWindowScalingFactor);
                    }

                    offset += 8;
                    break;

                default:
                    return ResolveXSettingsScale(xftDpiScale, gdkWindowScalingFactor);
            }
        }

        return ResolveXSettingsScale(xftDpiScale, gdkWindowScalingFactor);
    }

    internal static double? ResolveGdkEnvironmentScale(Func<string, string?> getEnvironmentVariable)
    {
        var hasGdkScale = TryParsePositiveScale(getEnvironmentVariable(GdkScaleEnvironmentVariable), out var gdkScale);
        var hasGdkDpiScale = TryParsePositiveScale(getEnvironmentVariable(GdkDpiScaleEnvironmentVariable), out var gdkDpiScale);

        if (hasGdkScale)
        {
            return hasGdkDpiScale ? gdkScale * gdkDpiScale : gdkScale;
        }

        if (hasGdkDpiScale)
        {
            return gdkDpiScale;
        }

        return null;
    }

    private static double? ResolveXSettingsScale(double? xftDpiScale, int? gdkWindowScalingFactor)
    {
        // When Xft/DPI already carries a non-unity scale (GNOME, xwayland-satellite,
        // custom XFCE DPI), use it directly because desktop daemons already fold
        // Gdk/WindowScalingFactor into Xft/DPI. Otherwise (e.g. XFCE/Cinnamon 2x
        // leaving Xft/DPI at 96 DPI), honor Gdk/WindowScalingFactor.
        if (xftDpiScale.HasValue && IsNonUnityScale(xftDpiScale.Value))
        {
            return xftDpiScale.Value;
        }

        if (gdkWindowScalingFactor is > 1)
        {
            return gdkWindowScalingFactor.Value;
        }

        if (xftDpiScale.HasValue)
        {
            return xftDpiScale.Value;
        }

        return gdkWindowScalingFactor;
    }

    private static bool IsNonUnityScale(double value)
    {
        return double.IsFinite(value)
            && value > 0d
            && Math.Abs(value - 1d) >= ScaleEpsilon;
    }

    private static bool TryParsePositiveScale(string? rawValue, out double parsed)
    {
        if (!string.IsNullOrWhiteSpace(rawValue)
            && double.TryParse(rawValue.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
            && double.IsFinite(parsed)
            && parsed > 0d)
        {
            return true;
        }

        parsed = 0d;
        return false;
    }

    private static double NormalizePlatformScaleFactor(double value)
    {
        if (!double.IsFinite(value) || value <= 0d)
        {
            return DefaultUiScaleFactor;
        }

        return Math.Round(
            Math.Clamp(value, MinimumPlatformScaleFactor, MaximumPlatformScaleFactor),
            2,
            MidpointRounding.AwayFromZero);
    }

    private static string FormatPlatformEnvironmentScaleFactor(double value)
    {
        return NormalizePlatformScaleFactor(value).ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static ushort ReadUInt16(ReadOnlySpan<byte> bytes, bool isLittleEndian)
    {
        return isLittleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(bytes)
            : BinaryPrimitives.ReadUInt16BigEndian(bytes);
    }

    private static int ReadInt32(ReadOnlySpan<byte> bytes, bool isLittleEndian)
    {
        return isLittleEndian
            ? BinaryPrimitives.ReadInt32LittleEndian(bytes)
            : BinaryPrimitives.ReadInt32BigEndian(bytes);
    }

    private static uint ReadUInt32(ReadOnlySpan<byte> bytes, bool isLittleEndian)
    {
        return isLittleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes)
            : BinaryPrimitives.ReadUInt32BigEndian(bytes);
    }

    private static class NativeX11ScaleProbe
    {
        private const string LibX11 = "libX11.so.6";
        private const nint MaxPropertyLengthWords = 65536; // 256 KiB

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int XErrorHandler(nint display, nint errorEvent);

        private static readonly XErrorHandler IgnoreErrorHandler = static (_, _) => 0;

        public static LinuxX11ScaleProbeResult? TryProbe()
        {
            nint display = IntPtr.Zero;
            nint previousErrorHandler = IntPtr.Zero;
            var errorHandlerInstalled = false;

            try
            {
                display = XOpenDisplay(IntPtr.Zero);
                if (display == IntPtr.Zero)
                {
                    return null;
                }

                // Prevent transient X11 errors (e.g. an XSETTINGS owner exiting mid-query)
                // from invoking Xlib's default fatal error handler.
                previousErrorHandler = XSetErrorHandler(IgnoreErrorHandler);
                errorHandlerInstalled = true;

                var xrdbScale = TryReadXrdbScale(display);
                var xSettingsScale = TryReadXSettingsScale(display);
                return new LinuxX11ScaleProbeResult(xrdbScale, xSettingsScale);
            }
            catch (DllNotFoundException)
            {
                return null;
            }
            catch (EntryPointNotFoundException)
            {
                return null;
            }
            catch (BadImageFormatException)
            {
                return null;
            }
            finally
            {
                if (errorHandlerInstalled)
                {
                    try
                    {
                        _ = XSetErrorHandlerPointer(previousErrorHandler);
                    }
                    catch
                    {
                        // Ignore cleanup errors on shutdown.
                    }
                }

                if (display != IntPtr.Zero)
                {
                    try
                    {
                        _ = XCloseDisplay(display);
                    }
                    catch
                    {
                        // Ignore cleanup errors on shutdown.
                    }
                }
            }
        }

        private static double? TryReadXrdbScale(nint display)
        {
            var resourceAtom = XInternAtom(display, "RESOURCE_MANAGER", 1);
            if (resourceAtom == 0)
            {
                return null;
            }

            var rootWindow = XDefaultRootWindow(display);
            var bytes = TryReadByteProperty(display, rootWindow, resourceAtom);
            if (bytes is null || bytes.Length == 0)
            {
                return null;
            }

            return ParseXrdbXftDpiScale(Encoding.UTF8.GetString(bytes));
        }

        private static double? TryReadXSettingsScale(nint display)
        {
            var screenNumber = XDefaultScreen(display);
            var selectionAtom = XInternAtom(display, $"_XSETTINGS_S{screenNumber}", 1);
            var settingsAtom = XInternAtom(display, "_XSETTINGS_SETTINGS", 1);
            if (selectionAtom == 0 || settingsAtom == 0)
            {
                return null;
            }

            var ownerWindow = XGetSelectionOwner(display, selectionAtom);
            if (ownerWindow == 0)
            {
                return null;
            }

            var bytes = TryReadByteProperty(display, ownerWindow, settingsAtom);
            if (bytes is null || bytes.Length == 0)
            {
                return null;
            }

            return ParseXSettingsScale(bytes);
        }

        private static byte[]? TryReadByteProperty(nint display, nuint window, nuint propertyAtom)
        {
            var status = XGetWindowProperty(
                display,
                window,
                propertyAtom,
                0,
                MaxPropertyLengthWords,
                0,
                0,
                out _,
                out var actualFormat,
                out var itemCount,
                out _,
                out var propertyData);

            if (propertyData == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                if (status != 0 || actualFormat != 8 || itemCount == 0 || itemCount > int.MaxValue)
                {
                    return null;
                }

                var buffer = new byte[(int)itemCount];
                Marshal.Copy(propertyData, buffer, 0, buffer.Length);
                return buffer;
            }
            finally
            {
                _ = XFree(propertyData);
            }
        }

        [DllImport(LibX11)]
        private static extern nint XOpenDisplay(nint displayName);

        [DllImport(LibX11)]
        private static extern int XCloseDisplay(nint display);

        [DllImport(LibX11)]
        private static extern int XDefaultScreen(nint display);

        [DllImport(LibX11)]
        private static extern nuint XDefaultRootWindow(nint display);

        [DllImport(LibX11, CharSet = CharSet.Ansi)]
        private static extern nuint XInternAtom(nint display, [MarshalAs(UnmanagedType.LPUTF8Str)] string atomName, int onlyIfExists);

        [DllImport(LibX11)]
        private static extern nuint XGetSelectionOwner(nint display, nuint selection);

        [DllImport(LibX11)]
        private static extern int XGetWindowProperty(
            nint display,
            nuint window,
            nuint property,
            nint longOffset,
            nint longLength,
            int delete,
            nuint reqType,
            out nuint actualTypeReturn,
            out int actualFormatReturn,
            out nuint nitemsReturn,
            out nuint bytesAfterReturn,
            out nint propReturn);

        [DllImport(LibX11)]
        private static extern int XFree(nint data);

        [DllImport(LibX11)]
        private static extern nint XSetErrorHandler(XErrorHandler handler);

        [DllImport(LibX11, EntryPoint = "XSetErrorHandler")]
        private static extern nint XSetErrorHandlerPointer(nint handler);
    }
}
