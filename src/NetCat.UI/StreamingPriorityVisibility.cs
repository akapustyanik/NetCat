using System.Globalization;
using System.Windows;
using System.Windows.Data;
using NetCat.Core;

namespace NetCat.UI;

public sealed class StreamingPriorityVisibility : IValueConverter
{
    private static readonly string[] StreamingDomains =
    [
        "youtube.com", "youtu.be", "youtube-nocookie.com", "googlevideo.com",
        "twitch.tv", "ttvnw.net", "kick.com", "netflix.com", "nflxvideo.net",
        "rutube.ru", "vkvideo.ru", "vimeo.com", "dailymotion.com", "dai.ly",
        "okko.tv", "ivi.ru", "kinopoisk.ru", "primevideo.com", "disneyplus.com"
    ];

    internal static bool SupportsPreset(PriorityItem item) => item.Type == PriorityItemType.Domain &&
        item.Value.TrimEnd('.') is { } host &&
        StreamingDomains.Any(domain => host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is PriorityItem item && SupportsPreset(item) ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
