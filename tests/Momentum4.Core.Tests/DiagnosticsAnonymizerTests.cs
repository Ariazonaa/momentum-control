// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using Momentum4.Core.Diagnostics;
using Momentum4.Protocol;
using Momentum4.Protocol.Catalog;
using Momentum4.Protocol.Gaia;

namespace Momentum4.Core.Tests;

public sealed class DiagnosticsAnonymizerTests
{
    [Theory]
    [InlineData("Gerät 80:C3:BA:12:34:56 verbunden", "Gerät 80:C3:BA:xx:xx:xx verbunden")]
    [InlineData("Bluetooth48:45:e6:12:34:56-80:c3:ba:12:34:56#RFCOMM", "Bluetooth48:45:e6:xx:xx:xx-80:c3:ba:xx:xx:xx#RFCOMM")]
    [InlineData("MAC 80-C3-BA-9A-43-92.", "MAC 80-C3-BA-xx-xx-xx.")]
    public void Keeps_only_the_manufacturer_part_of_bluetooth_addresses(string input, string expected)
    {
        Assert.Equal(expected, DiagnosticsAnonymizer.Anonymize(input, []));
    }

    [Fact]
    public void Removes_device_names_from_logged_device_entries()
    {
        const string line = "RX 0495:1501 GetPairedDeviceInfo [01 01 00 4D 61 63 42 6F 6F 6B 20 50 72 6F 20 76 6F 6E 20 52 00] 19 ms OK";

        Assert.Equal("RX 0495:1501 GetPairedDeviceInfo [01 01 00 (Name entfernt)] 19 ms OK", DiagnosticsAnonymizer.Anonymize(line, []));
    }

    [Fact]
    public void Removes_device_names_from_raw_frames()
    {
        const string line = "RX 18 Byte: FF 03 00 0A 04 95 15 01 02 02 00 69 50 68 6F 6E 65 00";

        Assert.Equal("RX 18 Byte: FF 03 00 0A 04 95 15 01 02 02 00 (Name entfernt)", DiagnosticsAnonymizer.Anonymize(line, []));
    }

    [Fact]
    public void Replaces_sensitive_words_longest_first_and_case_insensitive()
    {
        const string text = "#1 Sample Headphones, #2 Tablet, Log in C:\\Users\\user123\\AppData, TABLET";

        var result = DiagnosticsAnonymizer.Anonymize(text, ["Tablet", "Sample Headphones", "user123", "Z", " "]);

        Assert.Equal("#1 <Gerät 1>, #2 <Gerät 3>, Log in C:\\Users\\<Gerät 2>\\AppData, <Gerät 3>", result);
    }

    [Fact]
    public void Leaves_other_hex_and_text_alone()
    {
        const string line = "RX 0495:1B01 GetAncModes [01 01 02 00 03 00] 21 ms OK – Firmware 3.37.3";

        Assert.Equal(line, DiagnosticsAnonymizer.Anonymize(line, []));
    }

    // Alle Namen und Seriennummern hier sind erfunden. „Kopfhörer“ steht in den Hexdumps als 4B 6F 70 66 68 C3 B6 72 65 72.
    [Theory]
    [InlineData("INF HeadsetLocator: Kandidat 'Mias 'Ohren' 4' 80:C3:BA:12:34:56: Windows-Verbindung ja, GAIA-Dienst ja.",
        "INF HeadsetLocator: Kandidat '(Name entfernt)' 80:C3:BA:xx:xx:xx: Windows-Verbindung ja, GAIA-Dienst ja.")]
    [InlineData("WRN HeadsetLocator: Gerät 'Mias Ohren' ist gekoppelt, lässt sich aber nicht öffnen.",
        "WRN HeadsetLocator: Gerät '(Name entfernt)' ist gekoppelt, lässt sich aber nicht öffnen.")]
    [InlineData("WRN HeadsetLocator: Gerät 'Mias MOMENTUM 4' lässt sich nicht prüfen: Bluetooth am PC aus?",
        "WRN HeadsetLocator: Gerät '(Name entfernt)' lässt sich nicht prüfen: Bluetooth am PC aus?")]
    [InlineData("INF RfcommTransport: Gerät 'Mias Ohren' 80:C3:BA:12:34:56, Windows-Verbindungsstatus: Connected.",
        "INF RfcommTransport: Gerät '(Name entfernt)' 80:C3:BA:xx:xx:xx, Windows-Verbindungsstatus: Connected.")]
    [InlineData("INF ControlPipe: m4ctl: rename Mias Ohren", "INF ControlPipe: m4ctl: rename (Name entfernt)")]
    [InlineData("INF ControlPipe: m4ctl: CONNECT Mias Tablet", "INF ControlPipe: m4ctl: CONNECT (Name entfernt)")]
    [InlineData("INF ControlPipe: m4ctl: conect Mias Tablet", "INF ControlPipe: m4ctl: conect (Name entfernt)")]
    [InlineData("WRN TrayController: Tray: Verbinden mit „Mias Tablet“ nicht ausgeführt: keine Antwort",
        "WRN TrayController: Tray: Verbinden mit „(Name entfernt)“ nicht ausgeführt: keine Antwort")]
    [InlineData("WRN TrayController: Tray: Connect to “Mias Tablet” nicht ausgeführt: keine Antwort",
        "WRN TrayController: Tray: Connect to “(Name entfernt)” nicht ausgeführt: keine Antwort")]
    [InlineData("  #1 Jo (dieser PC) – verbunden", "  #1 (Name entfernt) (dieser PC) – verbunden")]
    [InlineData("in C:\\Users\\jo\\AppData", "in C:\\Users\\(Name entfernt)\\AppData")]
    public void Removes_names_by_line_pattern_without_any_known_words(string input, string expected)
    {
        Assert.Equal(expected, DiagnosticsAnonymizer.Anonymize(input, []));
        Assert.Equal(expected + "\r\nnächste Zeile", DiagnosticsAnonymizer.Anonymize(input + "\r\nnächste Zeile", []));
    }

    [Theory]
    [InlineData("INF ControlPipe: m4ctl: status --json")]
    [InlineData("INF ControlPipe: m4ctl: mode anc")]
    [InlineData("INF ControlPipe: m4ctl: antiwind max")]
    [InlineData("WRN TrayController: Tray: Anti-Wind „Aus“ nicht ausgeführt: keine Antwort")]
    [InlineData("RX 0495:2901 SetLocalName [] 21 ms OK")]
    [InlineData("TX 0495:2802 GetLocalName []")]
    [InlineData("RX 0495:2981 SetLocalName [03] 21 ms ABGELEHNT")]
    [InlineData("TX 001D:0003 GetSerialNumber []")]
    [InlineData("RX 001D:0100 GetApiVersion [03 04] 12 ms OK")]
    [InlineData("TX 8 Byte: FF 03 00 00 04 95 28 02")]
    [InlineData("Empfang: InvalidHeader – Version 9 / Flags 0x00 ungültig: 1 Byte verworfen [FF]")]
    public void Keeps_lines_without_names(string line)
    {
        Assert.Equal(line, DiagnosticsAnonymizer.Anonymize(line, []));
    }

    [Theory]
    [InlineData("TX 0495:2801 SetLocalName [4B 6F 70 66]", "TX 0495:2801 SetLocalName [(Name entfernt)]")]
    [InlineData("RX 0495:2902 GetLocalName [4B 6F 70 66] 21 ms OK", "RX 0495:2902 GetLocalName [(Name entfernt)] 21 ms OK")]
    [InlineData("RX 0495:2882 Notification ? [4B 6F 70 66]", "RX 0495:2882 Notification ? [(Name entfernt)]")]
    [InlineData("RX 0495:2902 Antwort ohne Request GetLocalName [4B 6F 70 66] – als Zustandsmeldung übernommen.",
        "RX 0495:2902 Antwort ohne Request GetLocalName [(Name entfernt)] – als Zustandsmeldung übernommen.")]
    [InlineData("Unerwartete Antwort 0495:2902 Response [4B 6F 70 66] (verspätet oder ohne passenden Request) – ignoriert.",
        "Unerwartete Antwort 0495:2902 Response [(Name entfernt)] (verspätet oder ohne passenden Request) – ignoriert.")]
    [InlineData("RX 001D:0103 GetSerialNumber [39 39 30 30] 12 ms OK", "RX 001D:0103 GetSerialNumber [(Seriennummer entfernt)] 12 ms OK")]
    [InlineData("Unerwartete Antwort 001D:0103 Response [39 39 30 30] (verspätet oder ohne passenden Request) – ignoriert.",
        "Unerwartete Antwort 001D:0103 Response [(Seriennummer entfernt)] (verspätet oder ohne passenden Request) – ignoriert.")]
    [InlineData("Lesen von Behavior fehlgeschlagen, letzter Stand bleibt: Invalid device name (Payload: [4B 6F 07])",
        "Lesen von Behavior fehlgeschlagen, letzter Stand bleibt: Invalid device name (Payload: [(Inhalt entfernt)])")]
    [InlineData("Geräteeintrag: Index-Echo 1 statt 2 (Payload: [01 00 00 4B 6F])", "Geräteeintrag: Index-Echo 1 statt 2 (Payload: [(Inhalt entfernt)])")]
    [InlineData("Seriennummer nicht gelesen: Kein gültiges UTF-8 (Unable to translate bytes [E4] at index 2) (Payload: [39 39 E4])",
        "Seriennummer nicht gelesen: Kein gültiges UTF-8 (Unable to translate bytes [E4] at index 2) (Payload: [(Inhalt entfernt)])")]
    public void Removes_names_and_serial_number_from_logged_payloads(string input, string expected)
    {
        Assert.Equal(expected, DiagnosticsAnonymizer.Anonymize(input, []));
    }

    [Theory]
    [InlineData("TX 12 Byte: FF 03 00 04 04 95 28 01 4B 6F 70 66", "TX 12 Byte: FF 03 00 04 04 95 28 01 (Name entfernt)")]
    [InlineData("RX 12 Byte: FF 03 00 04 00 1D 01 03 39 39 30 30", "RX 12 Byte: FF 03 00 04 00 1D 01 03 (Seriennummer entfernt)")]
    // Mehrere Frames in einem Block: Nur der Name verschwindet, der folgende Frame bleibt lesbar.
    [InlineData("RX 21 Byte: FF 03 00 04 04 95 29 02 4B 6F 70 66 FF 03 00 01 04 95 07 03 64",
        "RX 21 Byte: FF 03 00 04 04 95 29 02 (Name entfernt) FF 03 00 01 04 95 07 03 64")]
    [InlineData("RX 21 Byte: FF 03 00 05 04 95 15 01 01 00 00 4B 6F FF 03 00 01 04 95 07 03 64",
        "RX 21 Byte: FF 03 00 05 04 95 15 01 01 00 00 (Name entfernt) FF 03 00 01 04 95 07 03 64")]
    [InlineData("Empfang: UnusualFlags – Frame mit Flags 0x02 [FF 03 02 00 04 04 95 29 02 4B 6F 70 66]",
        "Empfang: UnusualFlags – Frame mit Flags 0x02 [FF 03 02 00 04 04 95 29 02 (Name entfernt)]")]
    // Rest eines Frames aus dem vorigen Block: nicht zuzuordnen, könnte ein Name sein.
    [InlineData("RX 11 Byte: 70 66 FF 03 00 01 04 95 07 03 64", "RX 11 Byte: (Bruchstück entfernt) FF 03 00 01 04 95 07 03 64")]
    [InlineData("Empfang: DiscardedBytes – kein Start-of-Frame: 2 Byte verworfen [70 66]",
        "Empfang: DiscardedBytes – kein Start-of-Frame: 2 Byte verworfen [(Bruchstück entfernt)]")]
    public void Removes_names_and_serial_number_from_raw_blocks(string input, string expected)
    {
        Assert.Equal(expected, DiagnosticsAnonymizer.Anonymize(input, []));
    }

    [Fact]
    public void Log_ids_match_the_command_catalog()
    {
        foreach (var command in new[] { CommandCatalog.SetLocalName, CommandCatalog.GetLocalName, CommandCatalog.QcGetSerialNumber, CommandCatalog.GetPairedDeviceInfo })
        {
            var frame = GaiaFrameCodec.Encode(command.Vendor, command.Command.AsResponse(), "AAA Erfunden"u8.ToArray());
            var parsed = new GaiaFrameReader().Push(frame).Frames.Single();

            Assert.DoesNotContain("45 72 66 75", DiagnosticsAnonymizer.Anonymize($"Unerwartete Antwort {parsed} – ignoriert.", []));
            Assert.DoesNotContain("45 72 66 75", DiagnosticsAnonymizer.Anonymize($"RX {frame.Length} Byte: {Hex.Format(frame)}", []));
        }
    }

    [Fact]
    public void Short_and_generic_words_do_not_destroy_the_log()
    {
        const string log = """
            2026-01-02 03:04:05.123 INF GaiaCommandQueue: RX 0495:0703 GetBatteryLevel [64] 21 ms OK
            2026-01-02 03:04:05.124 INF RfcommTransport: Windows meldet Verbindungsstatus: Connected.
            2026-01-02 03:04:05.125 INF HeadsetHost: Protokoll-Logging an. Headset: MOMENTUM 4, Annahme
            """;

        Assert.Equal(log, DiagnosticsAnonymizer.Anonymize(log, ["RX", "OK", "an", "64", "123", "Headset", "windows", "MOMENTUM 4", "INF", "Anna"]));
    }

    [Fact]
    public void Replaces_short_names_only_as_whole_words()
    {
        Assert.Equal("<Gerät 1>-PC und Annahme", DiagnosticsAnonymizer.Anonymize("ANNA-PC und Annahme", ["Anna"]));
    }

    [Fact]
    public void Replaces_known_words_in_json_and_hex()
    {
        Assert.Equal("{ \"name\": \"<Gerät 1> laut\" }", DiagnosticsAnonymizer.Anonymize("{ \"name\": \"J\\u00FCrgens Ohr laut\" }", ["Jürgens Ohr"]));
        Assert.Equal("Malformed setter acknowledgement (Payload: [<Gerät 1>])",
            DiagnosticsAnonymizer.Anonymize("Malformed setter acknowledgement (Payload: [4B 6F 70 66 68 C3 B6 72 65 72])", ["Kopfhörer"]));
    }
}
