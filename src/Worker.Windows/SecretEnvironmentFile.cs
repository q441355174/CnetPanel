namespace CnetPanel.Worker.Windows;

internal static class SecretEnvironmentFile
{
    public static IReadOnlyDictionary<string, string> Read(string path)
    {
        // ponytail: Path.GetExtension(".env") is empty on the exact runtime file name.
        var fileName = Path.GetFileName(path);
        var isEnvFile = string.Equals(fileName, ".env", StringComparison.Ordinal) ||
            string.Equals(Path.GetExtension(path), ".env", StringComparison.Ordinal);
        if (!Path.IsPathFullyQualified(path) || !isEnvFile || !File.Exists(path) || File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
        {
            throw new InvalidOperationException("Secret environment file is invalid.");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            var separator = line.IndexOf('=');
            if (separator <= 0)
            {
                throw new InvalidOperationException("Secret environment file contains an invalid entry.");
            }

            var name = line[..separator];
            if (!IsValidName(name) || !values.TryAdd(name, Unescape(line[(separator + 1)..])))
            {
                throw new InvalidOperationException("Secret environment file contains an invalid entry.");
            }
        }

        return values;
    }

    private static bool IsValidName(string name) =>
        name.Length > 0 && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');

    private static string Unescape(string value)
    {
        var result = new System.Text.StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] != '\\')
            {
                if (value[index] == '\0')
                {
                    throw new InvalidOperationException("Secret environment file contains an invalid value.");
                }

                result.Append(value[index]);
                continue;
            }

            if (++index >= value.Length)
            {
                throw new InvalidOperationException("Secret environment file contains an invalid escape.");
            }

            result.Append(value[index] switch
            {
                '\\' => '\\',
                'r' => '\r',
                'n' => '\n',
                _ => throw new InvalidOperationException("Secret environment file contains an invalid escape."),
            });
        }

        return result.ToString();
    }
}
