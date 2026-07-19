using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Web;

namespace Tests.Unit;

public sealed class WebSecurityOptionsTests
{
    [Fact]
    public void FromConfiguration_DefaultsToLoopbackHttp()
    {
        var options = WebSecurityOptions.FromConfiguration(new ConfigurationBuilder().Build());

        Assert.Equal(["http://127.0.0.1:8443"], options.ListenUrls);
    }

    [Fact]
    public void FromConfiguration_RejectsNonLoopbackUrls()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Web:ListenUrls:0"] = "http://0.0.0.0:8443",
        }).Build();

        Assert.Throws<InvalidOperationException>(() => WebSecurityOptions.FromConfiguration(configuration));
    }

    [Fact]
    public void FromConfiguration_UsesSameAsRequestCookiePolicyForHttpLoopback()
    {
        var options = WebSecurityOptions.FromConfiguration(new ConfigurationBuilder().Build());

        Assert.Equal(CookieSecurePolicy.SameAsRequest, options.CookieSecurePolicy);
    }

    [Fact]
    public void FromConfiguration_UsesAlwaysCookiePolicyWhenAllUrlsAreHttps()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Web:ListenUrls:0"] = "https://127.0.0.1:8443",
        }).Build();

        var options = WebSecurityOptions.FromConfiguration(configuration);

        Assert.Equal(CookieSecurePolicy.Always, options.CookieSecurePolicy);
    }
}
