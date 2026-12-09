using System.Net;
using System.Net.Sockets;
using PhpFigher.Core.Models;

namespace PhpFigher.Core.Services;

public sealed record PortConflict(string ServiceName, int Port, int SuggestedPort);

public static class PortManager
{
    public static bool IsPortAvailable(int port)
    {
        if (port is < 1 or > 65535)
        {
            return false;
        }

        try
        {
            using var loopbackListener = new TcpListener(IPAddress.Loopback, port);
            loopbackListener.Start();
            loopbackListener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    public static int FindNextAvailablePort(int startPort)
    {
        for (var port = Math.Max(1024, startPort); port <= 65535; port++)
        {
            if (IsPortAvailable(port))
            {
                return port;
            }
        }

        throw new InvalidOperationException($"No available TCP port found starting from {startPort}.");
    }

    public static IReadOnlyList<PortConflict> CheckConflicts(StackConfig config, bool includeFastCgi)
    {
        var conflicts = new List<PortConflict>();

        if (!IsPortAvailable(config.Ports.HttpPort))
        {
            conflicts.Add(new PortConflict(
                config.WebServer.ToString(),
                config.Ports.HttpPort,
                FindNextAvailablePort(config.Ports.HttpPort + 1)));
        }

        if (!IsPortAvailable(config.Ports.MysqlPort))
        {
            conflicts.Add(new PortConflict(
                "MySQL",
                config.Ports.MysqlPort,
                FindNextAvailablePort(config.Ports.MysqlPort + 1)));
        }

        if (includeFastCgi && !IsPortAvailable(config.Ports.FastCgiPort))
        {
            conflicts.Add(new PortConflict(
                "PHP FastCGI",
                config.Ports.FastCgiPort,
                FindNextAvailablePort(config.Ports.FastCgiPort + 1)));
        }

        return conflicts;
    }
}
