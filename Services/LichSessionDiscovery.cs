using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text.Json;
using Ironmantle.Models;

namespace Ironmantle.Services;

public static class LichSessionDiscovery
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static string SessionDirectory => Path.Combine(Path.GetTempPath(), "simutronics", "sessions");

    public static IReadOnlyList<LichSessionDescriptor> Discover()
    {
        if (!Directory.Exists(SessionDirectory))
        {
            return [];
        }

        var listeners = GetListenerPorts();
        var occupiedPorts = GetOccupiedPorts();

        var sessions = new List<LichSessionDescriptor>();
        foreach (var file in Directory.EnumerateFiles(SessionDirectory))
        {
            try
            {
                var content = File.ReadAllText(file);
                var descriptor = JsonSerializer.Deserialize<LichSessionDescriptor>(content, SerializerOptions);
                if (descriptor is null || descriptor.Port <= 0 || string.IsNullOrWhiteSpace(descriptor.Name))
                {
                    continue;
                }

                sessions.Add(new LichSessionDescriptor
                {
                    Name = descriptor.Name,
                    Host = descriptor.Host,
                    Port = descriptor.Port,
                    Availability = ClassifyAvailability(descriptor.Port, listeners, occupiedPorts)
                });
            }
            catch
            {
                // Ignore malformed session descriptors and keep scanning.
            }
        }

        return sessions
            .OrderBy(session => session.Port)
            .ToArray();
    }

    public static LichSessionAvailability GetAvailability(int port)
    {
        return ClassifyAvailability(port, GetListenerPorts(), GetOccupiedPorts());
    }

    private static HashSet<int> GetListenerPorts()
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpListeners()
                .Select(endpoint => endpoint.Port)
                .ToHashSet();
        }
        catch
        {
            return [];
        }
    }

    private static HashSet<int> GetOccupiedPorts()
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpConnections()
                .SelectMany(connection => new[] { connection.LocalEndPoint.Port, connection.RemoteEndPoint.Port })
                .ToHashSet();
        }
        catch
        {
            return [];
        }
    }

    private static LichSessionAvailability ClassifyAvailability(
        int port,
        HashSet<int> listeners,
        HashSet<int> occupiedPorts)
    {
        if (listeners.Contains(port))
        {
            return LichSessionAvailability.Listening;
        }

        if (occupiedPorts.Contains(port))
        {
            return LichSessionAvailability.Occupied;
        }

        return LichSessionAvailability.Stale;
    }
}
