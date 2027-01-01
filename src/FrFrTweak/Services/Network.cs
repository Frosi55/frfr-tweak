using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using FrFrTweak.Core;
using FrFrTweak.Localization;

namespace FrFrTweak.Services;

public sealed record PingResult(int Sent, int Received, double Average, double Min, double Max, double Jitter)
{
    public double LossPercent => Sent == 0 ? 0 : (Sent - Received) * 100.0 / Sent;
}

public sealed record DnsProvider(string Name, string Primary, string? Secondary);

public sealed record ActiveAdapter(string Id, string Name, int Index, string? Gateway, IReadOnlyList<string> Dns);

public static class NetworkTests
{
    public static readonly DnsProvider[] Providers =
    [
        new("Cloudflare", "1.1.1.1", "1.0.0.1"),
        new("Google", "8.8.8.8", "8.8.4.4"),
        new("Quad9", "9.9.9.9", "149.112.112.112")
    ];

    private static readonly string[] TestDomains = ["roblox.com", "google.com", "discord.com", "battle.net", "youtube.com"];

    public static async Task<PingResult> PingAsync(string host, int count, int intervalMs)
    {
        var times = new List<double>();
        using var ping = new Ping();
        for (var i = 0; i < count; i++)
        {
            try
            {
                var reply = await ping.SendPingAsync(host, 1500);
                if (reply.Status == IPStatus.Success) times.Add(reply.RoundtripTime);
            }
            catch
            {
            }

            if (i < count - 1) await Task.Delay(intervalMs);
        }

        if (times.Count == 0) return new PingResult(count, 0, 0, 0, 0, 0);
        var jitter = times.Count > 1 ? times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average() : 0;
        return new PingResult(count, times.Count, times.Average(), times.Min(), times.Max(), jitter);
    }

    public static List<ActiveAdapter> ActiveAdapters()
    {
        var list = new List<ActiveAdapter>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            try
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var properties = nic.GetIPProperties();
                var gateway = properties.GatewayAddresses
                    .Select(g => g.Address)
                    .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
                if (gateway is null) continue;
                var dns = properties.DnsAddresses.Where(a => a.AddressFamily == AddressFamily.InterNetwork).Select(a => a.ToString()).ToList();
                list.Add(new ActiveAdapter(nic.Id, nic.Name, properties.GetIPv4Properties().Index, gateway.ToString(), dns));
            }
            catch
            {
            }
        }

        return list;
    }

    public static async Task<double?> DnsSpeedAsync(string server)
    {
        var samples = new List<double>();
        foreach (var domain in TestDomains)
        {
            for (var round = 0; round < 2; round++)
            {
                var time = await QueryAsync(server, domain);
                if (time is not null) samples.Add(time.Value);
            }
        }

        if (samples.Count < TestDomains.Length) return null;
        samples.Sort();
        return samples[samples.Count / 2];
    }

    private static async Task<double?> QueryAsync(string server, string domain)
    {
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(IPAddress.Parse(server), 53);
            var packet = BuildQuery(domain);
            var watch = Stopwatch.StartNew();
            await udp.SendAsync(packet);
            var receive = udp.ReceiveAsync();
            var finished = await Task.WhenAny(receive, Task.Delay(2000));
            if (finished != receive) return null;
            watch.Stop();
            var response = receive.Result.Buffer;
            return response.Length > 3 && response[0] == packet[0] && response[1] == packet[1] ? watch.Elapsed.TotalMilliseconds : null;
        }
        catch
        {
            return null;
        }
    }

    private static byte[] BuildQuery(string domain)
    {
        var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        var bytes = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
        foreach (var label in domain.Split('.'))
        {
            var data = Encoding.ASCII.GetBytes(label);
            bytes.Add((byte)data.Length);
            bytes.AddRange(data);
        }

        bytes.AddRange([0x00, 0x00, 0x01, 0x00, 0x01]);
        return bytes.ToArray();
    }
}

public sealed class DnsChangeStep(DnsProvider provider) : IStep
{
    private const string InterfacesPath = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    public string Title => Loc.F("dns.step.title", provider.Name);
    public string WhatItDoes => Loc.F("dns.step.what", provider.Name, provider.Primary, provider.Secondary ?? "-");
    public string Notice => Loc.T("dns.step.notice");
    public RiskLevel Risk => RiskLevel.Low;
    public string? Extra => provider.Primary;
    public bool RequiresRestart => false;

    public Task<StepResult> RunAsync(StepContext context, CancellationToken token) => Task.Run(() =>
    {
        var session = context.Session;
        var record = session.BeginRecord($"dns-{provider.Name.ToLowerInvariant()}", Title, "tweak", true);
        var adapters = NetworkTests.ActiveAdapters();
        if (adapters.Count == 0) return StepResult.Failed(Loc.T("unavail.network"));
        var netsh = CommandRunner.System32("netsh.exe");
        foreach (var adapter in adapters)
        {
            var key = $@"{InterfacesPath}\{adapter.Id}";
            session.ExportKey("HKLM", key);
            var configured = (RegistryStore.ReadValue("HKLM", key, "NameServer") as string ?? "")
                .Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
            if (configured.Length == 0)
            {
                record.UndoActions.Add(new UndoAction { Type = "Command", File = netsh, Arguments = $"interface ipv4 set dnsservers name={adapter.Index} source=dhcp" });
            }
            else
            {
                record.UndoActions.Add(new UndoAction { Type = "Command", File = netsh, Arguments = $"interface ipv4 set dnsservers name={adapter.Index} static {configured[0]} primary validate=no" });
                for (var i = 1; i < configured.Length; i++)
                {
                    record.UndoActions.Add(new UndoAction { Type = "Command", File = netsh, Arguments = $"interface ipv4 add dnsservers name={adapter.Index} {configured[i]} index={i + 1} validate=no" });
                }
            }

            var code = CommandRunner.Run(netsh, $"interface ipv4 set dnsservers name={adapter.Index} static {provider.Primary} primary validate=no", 60_000);
            if (provider.Secondary is not null)
            {
                CommandRunner.Run(netsh, $"interface ipv4 add dnsservers name={adapter.Index} {provider.Secondary} index=2 validate=no", 60_000);
            }

            record.Notes.Add($"{adapter.Name}: [{string.Join(", ", configured)}] -> {provider.Primary}, {provider.Secondary} (exit {code})");
            session.Log($"DNS {adapter.Name} -> {provider.Primary} exit {code}");
        }

        CommandRunner.Run(CommandRunner.System32("ipconfig.exe"), "/flushdns", 30_000);
        session.Commit(record);
        var applied = NetworkTests.ActiveAdapters().All(a => a.Dns.FirstOrDefault() == provider.Primary);
        return applied ? StepResult.Done(Loc.T("result.applied")) : StepResult.Partial(Loc.T("result.partial"));
    }, token);
}
