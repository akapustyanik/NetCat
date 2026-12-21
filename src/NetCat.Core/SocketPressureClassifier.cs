using System.Text.RegularExpressions;
namespace NetCat.Core;
public static class SocketPressureClassifier
{
    public static bool IsPressure(string text)=>text.Trim()=="10055"||Regex.IsMatch(text,@"(?i)\b(?:winsock|error|code|ошибка)\s*[=:]?\s*10055\b")||
        text.Contains("WSAENOBUFS",StringComparison.OrdinalIgnoreCase)||text.Contains("insufficient buffer",StringComparison.OrdinalIgnoreCase)||
        text.Contains("lacked sufficient buffer",StringComparison.OrdinalIgnoreCase)||text.Contains("no buffer space",StringComparison.OrdinalIgnoreCase);
}
