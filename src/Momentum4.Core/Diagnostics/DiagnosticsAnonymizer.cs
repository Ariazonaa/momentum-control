// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Momentum4.Protocol;

namespace Momentum4.Core.Diagnostics;

/// <summary>
/// Anonymisiert Texte für den Diagnose-Export (Spezifikation §21, docs/architecture.md §11): Bluetooth-Adressen behalten
/// nur den Herstellerteil, Gerätenamen und Seriennummer werden ersetzt – auch dort, wo sie nur als Hexdump stehen.
/// Zuerst nach dem Aufbau der Zeile: Das wirkt auch ohne Verbindung und für alte Namen, die niemand mehr kennt. Danach
/// kommen die gerade bekannten Wörter dran. Wer eine neue Zeile mit einem Namen loggt, ergänzt hier das Muster.
/// </summary>
public static partial class DiagnosticsAnonymizer
{
    private const string NameRemoved = "(Name entfernt)";
    private const string SerialRemoved = "(Seriennummer entfernt)";

    /// <summary>Ab dieser Länge werden Wörter auch mitten in anderen ersetzt, kürzere nur als ganzes Wort.</summary>
    private const int MinSubstringLength = 5;

    /// <summary>Produktnamen und Wörter aus dem Log selbst: als Gerätename verraten sie nichts, ersetzt machten sie das Log unlesbar.</summary>
    private static readonly FrozenSet<string> GenericWords = new[]
    {
        "MOMENTUM", "MOMENTUM 4", "MOMENTUM 5", "Bluetooth", "Windows", "Headset", "Gerät", "Name", "Dienst", "Kanal", "Verbindung", "Protokoll",
        "Service", "Transport", "Notification", "Response", "Request", "Command", "Control", "Byte", "GAIA", "RFCOMM", "Akku", "Equalizer", "Preset",
        "Tray", "Start", "Version", "Payload", "INF", "WRN", "ERR", "ein", "aus", "ist", "nicht",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="sensitiveWords"/>: Gerätenamen, Seriennummer, Rechnername, Benutzername … – werden durch „Gerät 1“
    /// usw. ersetzt (Groß-/Kleinschreibung egal, längere Wörter zuerst).
    /// </summary>
    public static string Anonymize(string text, IEnumerable<string> sensitiveWords)
    {
        text = MacAddress().Replace(text, m =>
        {
            var separator = m.Groups["sep"].Value;
            return string.Join(separator, m.Groups["oui"].Value.Split(separator)) + $"{separator}xx{separator}xx{separator}xx";
        });

        text = NameInLogLine().Replace(text, NameRemoved);
        text = NameInControlCommand().Replace(text, m => m.Groups["keep"].Value + NameRemoved);

        // Zuerst die Bruchstücke: Sie können selbst einen halben Frame-Kopf enthalten.
        text = LeadingFragment().Replace(text, m => m.Groups["head"].Value + "(Bruchstück entfernt)");
        text = NameLogged().Replace(text, m => $"{m.Groups["keep"].Value}{NameRemoved}]");
        text = NameFrame().Replace(text, m => m.Groups["keep"].Value + NameRemoved);
        text = SerialLogged().Replace(text, m => $"{m.Groups["keep"].Value}{SerialRemoved}]");
        text = SerialFrame().Replace(text, m => m.Groups["keep"].Value + SerialRemoved);
        text = StringInException().Replace(text, m => m.Groups["keep"].Value + "(Inhalt entfernt)]");

        text = ReplaceWords(text, sensitiveWords);

        // Nach den Wörtern, damit bekannte Namen hier ihre Nummer („Gerät 1“) behalten.
        text = NameInDeviceList().Replace(text, NameRemoved);
        return UserFolder().Replace(text, NameRemoved);
    }

    private static string ReplaceWords(string text, IEnumerable<string> sensitiveWords)
    {
        var words = sensitiveWords.Select(w => w.Trim())
            .Where(w => w.Length >= 3 && !GenericWords.Contains(w) && !(w.Length < 6 && w.All(char.IsAsciiDigit)))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(w => w.Length).ToList();
        if (words.Count == 0)
        {
            return text;
        }

        // Ein Durchgang für alle Wörter, damit keines in einem schon eingesetzten Platzhalter ersetzt wird.
        var pattern = string.Join('|', words.Select((word, index) => $"(?<w{index + 1}>{WordPattern(word)})"));
        return Regex.Replace(text, pattern, m =>
        {
            var index = 1;
            while (!m.Groups[$"w{index}"].Success)
            {
                index++;
            }

            return $"<Gerät {index}>";
        }, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Das Wort als Text, wie in JSON maskiert (<c>\u00FC</c>) und als Hexdump.</summary>
    private static string WordPattern(string word)
    {
        var plain = Regex.Escape(word);
        if (word.Length < MinSubstringLength)
        {
            plain = $@"(?<![\p{{L}}\p{{N}}]){plain}(?![\p{{L}}\p{{N}}])";
        }

        var variants = new List<string> { plain };
        var json = JsonEncodedText.Encode(word).ToString();
        if (json != word)
        {
            variants.Add(Regex.Escape(json));
        }

        var bytes = Encoding.UTF8.GetBytes(word);
        if (bytes.Length >= MinSubstringLength)
        {
            variants.Add($@"\b{Hex.Format(bytes)}\b");
        }

        return string.Join('|', variants);
    }

    // Keine \b-Grenzen: in „Bluetooth48:45:…-80:c3:…“ steht die Adresse direkt hinter Buchstaben bzw. einem Bindestrich.
    [GeneratedRegex(@"(?<![0-9A-Fa-f:])(?<oui>[0-9A-Fa-f]{2}(?<sep>[:-])[0-9A-Fa-f]{2}\k<sep>[0-9A-Fa-f]{2})\k<sep>[0-9A-Fa-f]{2}\k<sep>[0-9A-Fa-f]{2}\k<sep>[0-9A-Fa-f]{2}(?![0-9A-Fa-f])")]
    private static partial Regex MacAddress();

    // HeadsetLocator, RfcommTransport und Tray („Verbinden mit …“, deutsch und englisch). Bis zum letzten passenden Ende,
    // weil ein Name selbst Anführungszeichen enthalten darf.
    [GeneratedRegex(@"(?<=Kandidat ')[^\r\n]*(?=' [0-9A-Fa-fx:]{17}: Windows-Verbindung )"
        + @"|(?<=Gerät ')[^\r\n]*(?=' (?:ist gekoppelt, lässt|lässt sich nicht prüfen: |[0-9A-Fa-fx:]{17}, Windows-Verbindungsstatus))"
        + @"|(?<=Tray: (?:Verbinden mit „|Connect to “))[^\r\n]*(?=[“”] nicht ausgeführt: )")]
    private static partial Regex NameInLogLine();

    // m4ctl: Hinter rename und connect steht ein Name, hinter einem unbekannten (vertippten) Befehl womöglich auch.
    [GeneratedRegex(@"(?<keep>\bm4ctl: (?!(?:status|peers|battery|mode|strength|antiwind|soundmode|preset|bass|onhead|smartpause|touch|autoanswer|comfortcall|autooff"
        + @"|autopause|prompts|sidetone|immersive|headtracking|batteryprotect|transparency|help|-h|--help|/\?)(?:\s|$))\S+ )[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameInControlCommand();

    // Geräteliste in state.txt: „  #1 NAME (dieser PC) – verbunden“
    [GeneratedRegex(@"(?<=^  #\d+ )(?!<Gerät \d+>)[^\r\n]+?(?=(?: \(dieser PC\))?(?: – verbunden)?\r?$)", RegexOptions.Multiline)]
    private static partial Regex NameInDeviceList();

    // Der Profilordner kann anders heißen als der Benutzer; in JSON sind die Backslashes doppelt.
    [GeneratedRegex(@"(?<=[\\/]Users[\\/]{1,2})(?![<\\/])[^\\/\r\n:*?""<>|]+(?=[\\/])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UserFolder();

    // Protokoll-Log „RX 0495:1501 GetPairedDeviceInfo [idx prio status NAME… 00]“ sowie localName (Feature 20: 28xx und
    // die Antworten 29xx, ohne die Fehler ab 2980) – docs/protocol.md §6.6 und §6.11.
    [GeneratedRegex(@"(?<keep>0495:(?:1501\b[^\[\r\n]*\[(?:[0-9A-Fa-f]{2} ){3}|(?:28[0-9A-F]|29[0-7])[0-9A-F]\b[^\[\r\n]*\[))[0-9A-Fa-f][0-9A-Fa-f ]*\]")]
    private static partial Regex NameLogged();

    // Dasselbe als Rohframe „… 04 95 15 01 idx prio status NAME…“, bis zum Ende oder zum nächsten Frame-Anfang.
    [GeneratedRegex(@"(?<keep>\b04 95 (?:15 01 (?:[0-9A-F]{2} ){3}|(?:28 [0-9A-F]|29 [0-7])[0-9A-F] ))" + Bytes)]
    private static partial Regex NameFrame();

    // Seriennummer, docs/protocol.md §5.1: Antwort 0103 (0083 wäre die Notification).
    [GeneratedRegex(@"(?<keep>001D:(?:0103|0083)\b[^\[\r\n]*\[)[0-9A-Fa-f][0-9A-Fa-f ]*\]")]
    private static partial Regex SerialLogged();

    [GeneratedRegex(@"(?<keep>\b00 1D (?:01 03|00 83) )" + Bytes)]
    private static partial Regex SerialFrame();

    // Empfangene Bytes vor dem ersten Frame-Anfang: der Rest eines zerteilten Frames, ohne Kopf nicht zuzuordnen.
    [GeneratedRegex(@"(?<head>\bRX \d+ Byte: |\bEmpfang: [^\[\r\n]*\[)(?!FF)" + Bytes)]
    private static partial Regex LeadingFragment();

    // Fehlertexte der Decoder für Namen, Geräteeinträge und andere Zeichenketten enthalten die ganze Payload.
    [GeneratedRegex(@"(?<keep>(?:Invalid device name|Geräteeintrag|Kein gültiges UTF-8)[^\r\n]*?\(Payload: \[)[0-9A-F][0-9A-F ]*\]")]
    private static partial Regex StringInException();

    private const string FrameStart = "FF 0[134] 0[0-3] ";
    private const string Bytes = $"(?!{FrameStart})[0-9A-F]{{2}}(?: (?!{FrameStart})[0-9A-F]{{2}})*";
}
