using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Web;

namespace Tests.Unit;

public sealed class PanelAuthenticationOptionsTests
{
    [Fact]
    public void FromConfiguration_LoadsIdentityPasswordHash()
    {
        var hash = new PasswordHasher<PanelAuthenticationOptions>().HashPassword(null!, "correct-password");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Web:Admin:Username"] = "admin",
            ["Web:Admin:PasswordHash"] = hash,
        }).Build();

        var options = PanelAuthenticationOptions.FromConfiguration(configuration);

        Assert.Equal("admin", options.Username);
        Assert.True(options.VerifyPassword("correct-password"));
        Assert.False(options.VerifyPassword("incorrect-password"));
    }

    [Fact]
    public void FromConfiguration_RejectsMissingCredentials()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection().Build();

        Assert.Throws<InvalidOperationException>(() => PanelAuthenticationOptions.FromConfiguration(configuration));
    }
}
