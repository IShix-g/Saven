using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Saven.Editor
{
    internal sealed class SnapshotDateFormatter : IDisposable
    {
#if UNITY_EDITOR_OSX
        const string _coreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        const long _noStyle = 0;
        const long _shortStyle = 1;
        const uint _utf8Encoding = 0x08000100;
        static readonly DateTime s_coreFoundationEpoch = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IntPtr _dateFormatter;
        IntPtr _timeFormatter;
#endif
        readonly CultureInfo _culture;

        public SnapshotDateFormatter()
        {
#if UNITY_EDITOR_OSX
            var locale = CFLocaleCopyCurrent();
            try
            {
                _dateFormatter = CFDateFormatterCreate(IntPtr.Zero, locale, _shortStyle, _noStyle);
                _timeFormatter = CFDateFormatterCreate(IntPtr.Zero, locale, _noStyle, _shortStyle);
            }
            finally
            {
                if (locale != IntPtr.Zero)
                    CFRelease(locale);
            }
#endif
            _culture = GetDateCulture();
        }

        public string Format(DateTime utcDate)
        {
#if UNITY_EDITOR_OSX
            var seconds = (utcDate - s_coreFoundationEpoch).TotalSeconds;
            var date = FormatNative(_dateFormatter, seconds);
            var time = FormatNative(_timeFormatter, seconds);
            if (date != null && time != null)
                return date + " " + time;
#endif
            var localDate = utcDate.ToLocalTime();
            return localDate.ToString("d", _culture) + " " + localDate.ToString("t", _culture);
        }

        public void Dispose()
        {
#if UNITY_EDITOR_OSX
            ReleaseFormatter(ref _dateFormatter);
            ReleaseFormatter(ref _timeFormatter);
#endif
        }

#if UNITY_EDITOR_OSX
        static string FormatNative(IntPtr formatter, double seconds)
        {
            if (formatter == IntPtr.Zero)
                return null;

            var text = CFDateFormatterCreateStringWithAbsoluteTime(IntPtr.Zero, formatter, seconds);
            if (text == IntPtr.Zero)
                return null;

            try
            {
                var utf8 = new byte[checked((int)CFStringGetLength(text).ToInt64() * 4 + 1)];
                return CFStringGetCString(text, utf8, (IntPtr)utf8.Length, _utf8Encoding)
                    ? Encoding.UTF8.GetString(utf8, 0, Array.IndexOf(utf8, (byte)0))
                    : null;
            }
            finally
            {
                CFRelease(text);
            }
        }

        static void ReleaseFormatter(ref IntPtr formatter)
        {
            if (formatter == IntPtr.Zero)
                return;

            CFRelease(formatter);
            formatter = IntPtr.Zero;
        }
#endif

        static CultureInfo GetDateCulture()
        {
#if UNITY_EDITOR_WIN
            // The Editor thread's culture can differ from the user's regional format.
            var locale = new StringBuilder(85);
            if (GetUserDefaultLocaleName(locale, locale.Capacity) > 0)
                return GetCultureOrDefault(locale.ToString());
#elif UNITY_EDITOR_LINUX
            var locale = Environment.GetEnvironmentVariable("LC_ALL");
            if (string.IsNullOrEmpty(locale))
                locale = Environment.GetEnvironmentVariable("LC_TIME");
            if (string.IsNullOrEmpty(locale))
                locale = Environment.GetEnvironmentVariable("LANG");
            if (!string.IsNullOrEmpty(locale))
            {
                var suffix = locale.IndexOfAny(new[] { '.', '@' });
                if (suffix >= 0)
                    locale = locale.Substring(0, suffix);
                return GetCultureOrDefault(locale.Replace('_', '-'));
            }
#endif
            return CultureInfo.CurrentCulture;
        }

#if UNITY_EDITOR_WIN || UNITY_EDITOR_LINUX
        static CultureInfo GetCultureOrDefault(string locale)
        {
            try
            {
                return new CultureInfo(locale, useUserOverride: true);
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.CurrentCulture;
            }
        }
#endif

#if UNITY_EDITOR_WIN
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int GetUserDefaultLocaleName(StringBuilder locale, int capacity);
#endif

#if UNITY_EDITOR_OSX
        [DllImport(_coreFoundation)]
        static extern IntPtr CFLocaleCopyCurrent();

        [DllImport(_coreFoundation)]
        static extern IntPtr CFDateFormatterCreate(IntPtr allocator, IntPtr locale, long dateStyle, long timeStyle);

        [DllImport(_coreFoundation)]
        static extern IntPtr CFDateFormatterCreateStringWithAbsoluteTime(IntPtr allocator, IntPtr formatter, double seconds);

        [DllImport(_coreFoundation)]
        static extern IntPtr CFStringGetLength(IntPtr text);

        [DllImport(_coreFoundation)]
        [return: MarshalAs(UnmanagedType.I1)]
        static extern bool CFStringGetCString(IntPtr text, [Out] byte[] buffer, IntPtr bufferSize, uint encoding);

        [DllImport(_coreFoundation)]
        static extern void CFRelease(IntPtr value);
#endif
    }
}
