using System.Net.Sockets;

namespace CnetPanel.Supervisor.Daemon.Control;

public interface IReadinessProbe
{
    Task<bool> IsReadyAsync(string upstreamTarget, string? healthCheckUrl, CancellationToken cancellationToken);
}

public sealed class NetworkReadinessProbe(HttpClient httpClient) : IReadinessProbe
{
    public async Task<bool> IsReadyAsync(string upstreamTarget, string? healthCheckUrl, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(healthCheckUrl))
        {
            try
            {
                using var response = await httpClient.GetAsync(healthCheckUrl, cancellationToken).ConfigureAwait(false);
                return response.IsSuccessStatusCode;
            }
            catch (HttpRequestException)
            {
                return false;
            }
        }

        if (!Uri.TryCreate($"http://{upstreamTarget}", UriKind.Absolute, out var uri))
        {
            return false;
        }

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(uri.Host, uri.Port, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }
}
