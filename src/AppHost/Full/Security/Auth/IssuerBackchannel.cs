using System.Net.Sockets;

namespace WebAPI.Auth;

/// <summary>Only the TCP destination changes. Discovery, Host, redirects and issuer checks use the public URI.</summary>
internal static class IssuerBackchannel
{
    public static HttpMessageHandler Create(FrostStreamAuthOptions auth)
    {
        var issuer = new Uri(auth.Authority);
        var target = new Uri(auth.LoopbackBackchannel);
        return new SocketsHttpHandler
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            ConnectCallback = async (context, ct) =>
            {
                if (context.DnsEndPoint.Host != issuer.Host || context.DnsEndPoint.Port != issuer.Port ||
                    context.InitialRequestMessage.RequestUri?.Scheme != Uri.UriSchemeHttp)
                    throw new HttpRequestException("Unexpected loopback issuer endpoint.");

                var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try
                {
                    await socket.ConnectAsync(target.Host, target.Port, ct);
                    return new NetworkStream(socket, ownsSocket: true);
                }
                catch
                {
                    socket.Dispose();
                    throw;
                }
            }
        };
    }
}
