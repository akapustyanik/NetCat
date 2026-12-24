using NetCat.Engine;

namespace NetCat.Network;

// ERR-10f: single ObserverError subscription for production ProcessHosts. The channel
// carries observer exceptions (Line/Exited/pressure handlers) and stop-timeout facts;
// without a subscriber a 15-second sing-box/tor/zapret stop stays anonymous in
// diagnostic.log. All six hosts share this one pattern so their lines never diverge.
internal static class ProcessHostObserverError
{
    /// <summary>Routes a host's ObserverError channel into its diagnostic log:
    /// process name + exception type + redacted reason. The channel's own try/catch
    /// (ProcessHost.ReportObserverError) already absorbs failures of the log itself.</summary>
    public static ProcessHost LogObserverErrors(this ProcessHost host, string processName, Action<string> log)
    {
        host.ObserverError = error => log($"{processName}: {error.GetType().Name}: {ProcessHost.Redact(error.Message)}");
        return host;
    }
}
