using System.IO.Pipes;
using System.Net.Sockets;
using Grpc.Net.Client;

namespace CnetPanel.Shared.Transport;

public static class GrpcChannelFactory
{
    public static GrpcChannel Create(LocalIpcEndpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.TransportKind == LocalIpcTransportKind.NamedPipe && !OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Named Pipe gRPC transport requires Windows.");
        }

        var handler = new SocketsHttpHandler
        {
            ConnectCallback = endpoint.TransportKind switch
            {
                LocalIpcTransportKind.UnixDomainSocket => (_, cancellationToken) => ConnectUnixSocketAsync(endpoint.Address, cancellationToken),
                LocalIpcTransportKind.NamedPipe => (_, cancellationToken) => ConnectNamedPipeAsync(endpoint.Address, cancellationToken),
                _ => throw new PlatformNotSupportedException("Unsupported local IPC transport."),
            },
        };
        return GrpcChannel.ForAddress("http://localhost", new GrpcChannelOptions { HttpHandler = handler });
    }

    private static async ValueTask<Stream> ConnectUnixSocketAsync(string path, CancellationToken cancellationToken)
    {
        var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
        try
        {
            await socket.ConnectAsync(new UnixDomainSocketEndPoint(path), cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async ValueTask<Stream> ConnectNamedPipeAsync(string pipeName, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Named Pipe gRPC transport requires Windows.");
        }

        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(cancellationToken).ConfigureAwait(false);
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }
}
