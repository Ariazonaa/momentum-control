// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using Microsoft.Extensions.Logging;
using Momentum4.Bluetooth.Rfcomm;
using Momentum4.Core.Transport;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Momentum4.Bluetooth.Discovery;

public sealed class HeadsetLocator(ILogger<HeadsetLocator> logger) : IHeadsetLocator
{
    public async Task<IReadOnlyList<HeadsetCandidate>> FindAsync(CancellationToken cancellationToken)
    {
        var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
        var infos = await DeviceInformation.FindAllAsync(selector).AsTask(cancellationToken);
        logger.LogDebug("{Count} gekoppelte Bluetooth-Geräte gefunden.", infos.Count);

        PairedDevice[] paired = [.. infos.Select(info => new PairedDevice(info.Id, info.Name))];
        return await HeadsetSearch.FindAsync(paired, (device, allowUncached) => InspectAsync(device, allowUncached, cancellationToken), logger);
    }

    private async Task<HeadsetCandidate?> InspectAsync(PairedDevice paired, bool allowUncached, CancellationToken cancellationToken)
    {
        using var device = await BluetoothDevice.FromIdAsync(paired.Id).AsTask(cancellationToken);
        if (device is null)
        {
            return null;
        }

        var connected = device.ConnectionStatus == BluetoothConnectionStatus.Connected;

        // Eine SDP-Abfrage über Funk nur, wenn das Headset gerade verbunden ist.
        var resolved = await GaiaServiceResolver.ResolveAsync(device, allowUncached && connected, logger, cancellationToken);
        resolved?.Service.Dispose();

        return new HeadsetCandidate(new BluetoothAddress(device.BluetoothAddress), device.Name, connected, resolved is not null);
    }
}
