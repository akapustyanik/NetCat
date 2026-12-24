// =================================================================================================
//  WfpProbe — minimal connection probe for the NetCat WFP checklist.
//
//  The ONLY signal that matters is the exit code:
//     0 = the operation succeeded (TCP connection established / name resolved)
//     1 = it failed (blocked by WFP / unreachable / timeout / resolver error)
//     2 = bad usage
//
//  Usage:
//     WfpProbe.exe tcp <host-or-ip> <port> [timeoutMs]
//     WfpProbe.exe dns <hostname>
//
//  IMPORTANT: run this exe DIRECTLY (not via `dotnet WfpProbe.dll`). WFP attributes an outbound
//  connection to the process image file (ALE_APP_ID), so the permit filter must match THIS exe's
//  path. Invoking through `dotnet` would attribute the connection to dotnet.exe instead.
// =================================================================================================

int rc;
try
{
    rc = Run(args);
}
catch (Exception ex)
{
    Console.Error.WriteLine($"probe error: {ex.Message}");
    rc = 1;
}
return rc;

static int Run(string[] args)
{
    if (args.Length < 2)
    {
        Console.Error.WriteLine("usage: WfpProbe.exe tcp <host> <port> [timeoutMs] | dns <hostname>");
        return 2;
    }

    string mode = args[0].ToLowerInvariant();
    switch (mode)
    {
        case "tcp":
        {
            if (args.Length < 3) { Console.Error.WriteLine("tcp: need <host> and <port>"); return 2; }
            string host = args[1];
            if (!int.TryParse(args[2], out int port)) { Console.Error.WriteLine("tcp: port must be an integer"); return 2; }
            int timeoutMs = args.Length > 3 && int.TryParse(args[3], out int t) ? t : 5000;

            using var client = new System.Net.Sockets.TcpClient();
            try
            {
                var connectTask = client.ConnectAsync(host, port);
                if (!connectTask.Wait(timeoutMs))
                {
                    Console.WriteLine($"tcp {host}:{port} -> TIMEOUT after {timeoutMs}ms");
                    return 1;
                }
                bool connected = client.Connected;
                Console.WriteLine($"tcp {host}:{port} -> {(connected ? "CONNECTED" : "FAILED")}");
                return connected ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"tcp {host}:{port} -> FAILED: {ex.GetBaseException().Message}");
                return 1;
            }
        }

        case "dns":
        {
            string host = args[1];
            try
            {
                var addrs = System.Net.Dns.GetHostAddresses(host);
                Console.WriteLine($"dns {host} -> RESOLVED: {string.Join(", ", addrs.Select(a => a.ToString()))}");
                return addrs.Length > 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"dns {host} -> FAILED: {ex.GetBaseException().Message}");
                return 1;
            }
        }

        default:
            Console.Error.WriteLine($"unknown mode: {mode}");
            return 2;
    }
}