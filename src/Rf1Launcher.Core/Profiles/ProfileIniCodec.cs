using System.Runtime.InteropServices;
using System.Text;

namespace Rf1Launcher.Core.Profiles;

/// <summary>
/// Legacy Windows ANSI (CP_ACP, no BOM) + CRLF reader/writer and section-aware INI/PLR editor
/// matching rFactor 1 file format conventions.
/// </summary>
internal static class ProfileIniCodec
{
    private const uint CpAcp = 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int MultiByteToWideChar(
        uint codePage,
        uint dwFlags,
        byte[] lpMultiByteStr,
        int cbMultiByte,
        [Out] char[]? lpWideCharStr,
        int cchWideChar);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int WideCharToMultiByte(
        uint codePage,
        uint dwFlags,
        char[] lpWideCharStr,
        int cchWideChar,
        [Out] byte[]? lpMultiByteStr,
        int cbMultiByte,
        IntPtr lpDefaultChar,
        IntPtr lpUsedDefaultChar);

    public static List<string> SplitTemplateLines(string template)
    {
        var lines = new List<string>();
        using var reader = new StringReader(template);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines;
    }

    public static string[] ReadAllLinesLegacyAnsi(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        return DecodeLines(bytes);
    }

    public static string[] DecodeLines(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return Array.Empty<string>();
        }

        string text;
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }
        else if (OperatingSystem.IsWindows())
        {
            var charCount = MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, null, 0);
            if (charCount > 0)
            {
                var chars = new char[charCount];
                MultiByteToWideChar(CpAcp, 0, bytes, bytes.Length, chars, charCount);
                text = new string(chars);
            }
            else
            {
                text = Encoding.Latin1.GetString(bytes);
            }
        }
        else
        {
            text = Encoding.Latin1.GetString(bytes);
        }

        var lines = new List<string>();
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            lines.Add(line);
        }

        return lines.ToArray();
    }

    public static void WriteAllLinesLegacyAnsiCrlf(string filePath, IEnumerable<string> lines)
    {
        var fullPath = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var lineList = lines as IReadOnlyList<string> ?? lines.ToList();
        var content = lineList.Count == 0
            ? string.Empty
            : string.Join("\r\n", lineList) + "\r\n";

        byte[] bytes;
        if (content.Length == 0)
        {
            bytes = Array.Empty<byte>();
        }
        else if (OperatingSystem.IsWindows())
        {
            var chars = content.ToCharArray();
            var byteCount = WideCharToMultiByte(CpAcp, 0, chars, chars.Length, null, 0, IntPtr.Zero, IntPtr.Zero);
            if (byteCount > 0)
            {
                bytes = new byte[byteCount];
                WideCharToMultiByte(CpAcp, 0, chars, chars.Length, bytes, byteCount, IntPtr.Zero, IntPtr.Zero);
            }
            else
            {
                bytes = Encoding.Latin1.GetBytes(content);
            }
        }
        else
        {
            bytes = Encoding.Latin1.GetBytes(content);
        }

        var tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        catch
        {
            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch
            {
                // Best-effort cleanup of temp file.
            }

            throw;
        }
    }

    public static void UpdateKeysInSection(
        List<string> lines,
        string targetSection,
        IReadOnlyDictionary<string, string> updates,
        bool quoteValues = true,
        bool insertMissing = true)
    {
        if (updates.Count == 0)
        {
            return;
        }

        var remaining = new Dictionary<string, string>(updates, StringComparer.OrdinalIgnoreCase);
        var normalizedTarget = NormalizeSectionName(targetSection);
        var (sectionStart, sectionEnd) = FindSectionBounds(lines, normalizedTarget);

        if (sectionStart >= 0)
        {
            UpdateRange(lines, sectionStart + 1, sectionEnd, remaining, quoteValues);
            if (insertMissing && remaining.Count > 0)
            {
                var insertIndex = sectionEnd;
                while (insertIndex > sectionStart + 1 && string.IsNullOrWhiteSpace(lines[insertIndex - 1]))
                {
                    insertIndex--;
                }

                foreach (var (key, value) in remaining)
                {
                    lines.Insert(insertIndex++, FormatKeyValue(key, value, quoteValues));
                }
            }
        }
        else if (insertMissing)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1]))
            {
                lines.Add(string.Empty);
            }

            var headerText = targetSection.Trim();
            if (!headerText.StartsWith('[') || !headerText.EndsWith(']'))
            {
                headerText = $"[ {normalizedTarget} ]";
            }

            lines.Add(headerText);
            foreach (var (key, value) in remaining)
            {
                lines.Add(FormatKeyValue(key, value, quoteValues));
            }
        }
    }

    public static void UpdateExistingKeysAnywhere(
        List<string> lines,
        IReadOnlyDictionary<string, string> updates,
        bool quoteValues = true)
    {
        if (updates.Count == 0)
        {
            return;
        }

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(';') || IsSectionHeader(trimmed))
            {
                continue;
            }

            var eqIndex = line.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var key = line[..eqIndex].Trim();
            if (!updates.TryGetValue(key, out var newValue))
            {
                continue;
            }

            lines[i] = RewriteLinePreservingComment(line, eqIndex, key, newValue, quoteValues);
        }
    }

    public static bool TryReadKeyValue(string rawLine, out string key, out string value)
    {
        key = string.Empty;
        value = string.Empty;

        var trimmed = rawLine.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(';') || IsSectionHeader(trimmed))
        {
            return false;
        }

        var eqIndex = trimmed.IndexOf('=');
        if (eqIndex <= 0)
        {
            return false;
        }

        key = trimmed[..eqIndex].Trim();
        var valuePart = trimmed[(eqIndex + 1)..];
        var commentIdx = FindCommentOutsideQuotes(valuePart, 0);
        if (commentIdx >= 0)
        {
            valuePart = valuePart[..commentIdx];
        }

        var cleaned = valuePart.Trim();
        if (cleaned.Length >= 2 && cleaned[0] == '"' && cleaned[^1] == '"')
        {
            cleaned = cleaned[1..^1];
        }

        value = cleaned;
        return key.Length > 0;
    }

    public static bool IsSectionHeader(string trimmedLine) =>
        trimmedLine.Length >= 2 && trimmedLine[0] == '[' && trimmedLine[^1] == ']';

    public static string NormalizeSectionName(string sectionHeader) =>
        sectionHeader.Trim().Trim('[', ']').Trim();

    private static void UpdateRange(
        List<string> lines,
        int startInclusive,
        int endExclusive,
        Dictionary<string, string> remaining,
        bool quoteValues)
    {
        for (var i = startInclusive; i < endExclusive && remaining.Count > 0; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal) || trimmed.StartsWith(';') || IsSectionHeader(trimmed))
            {
                continue;
            }

            var eqIndex = line.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            var key = line[..eqIndex].Trim();
            if (!remaining.TryGetValue(key, out var newValue))
            {
                continue;
            }

            lines[i] = RewriteLinePreservingComment(line, eqIndex, key, newValue, quoteValues);
            remaining.Remove(key);
        }
    }

    private static string RewriteLinePreservingComment(
        string line,
        int eqIndex,
        string key,
        string newValue,
        bool quoteValues)
    {
        var formattedValue = quoteValues ? $"\"{newValue}\"" : newValue;
        var commentIdx = FindCommentOutsideQuotes(line, eqIndex + 1);
        var trailingComment = commentIdx >= 0 ? " " + line[commentIdx..] : string.Empty;
        var leadingWhitespace = line[..(line.Length - line.TrimStart().Length)];
        return $"{leadingWhitespace}{key}={formattedValue}{trailingComment}";
    }

    private static string FormatKeyValue(string key, string value, bool quoteValues) =>
        quoteValues ? $"{key}=\"{value}\"" : $"{key}={value}";

    private static int FindCommentOutsideQuotes(string text, int startIndex)
    {
        var inQuotes = false;
        for (var i = startIndex; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (!inQuotes && ch == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                return i;
            }
        }

        return -1;
    }

    private static (int Start, int End) FindSectionBounds(List<string> lines, string normalizedTarget)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var trimmed = lines[i].Trim();
            if (!IsSectionHeader(trimmed))
            {
                continue;
            }

            if (string.Equals(NormalizeSectionName(trimmed), normalizedTarget, StringComparison.OrdinalIgnoreCase))
            {
                var end = lines.Count;
                for (var j = i + 1; j < lines.Count; j++)
                {
                    if (IsSectionHeader(lines[j].Trim()))
                    {
                        end = j;
                        break;
                    }
                }

                return (i, end);
            }
        }

        return (-1, -1);
    }
}
