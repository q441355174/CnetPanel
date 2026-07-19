using CnetPanel.Worker.Windows;

namespace Tests.Integration.Windows;

public sealed class SecretEnvironmentFileTests
{
    [Fact]
    public void Read_UnescapesValidValues()
    {
        var path = CreateFile("API_KEY=a\\nb\\r\\\\c\nEMPTY=\n");
        try
        {
            var values = SecretEnvironmentFile.Read(path);

            Assert.Equal("a\nb\r\\c", values["API_KEY"]);
            Assert.Equal(string.Empty, values["EMPTY"]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("BAD-NAME=value\n")]
    [InlineData("KEY=value\nKEY=other\n")]
    [InlineData("KEY=value\\x\n")]
    [InlineData("KEY=value\\\n")]
    public void Read_RejectsInvalidEntries(string content)
    {
        var path = CreateFile(content);
        try
        {
            Assert.Throws<InvalidOperationException>(() => SecretEnvironmentFile.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string CreateFile(string content)
    {
        var path = Path.Combine(Path.GetTempPath(), $"netpanel-secret-env-{Guid.NewGuid():N}.env");
        File.WriteAllText(path, content);
        return path;
    }
}
