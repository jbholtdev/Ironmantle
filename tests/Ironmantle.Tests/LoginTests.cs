using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Ironmantle.Services;

namespace Ironmantle.Tests;

public class LoginTests
{
    [Fact]
    public async Task A_server_with_another_certificate_is_refused_before_anything_is_sent()
    {
        using var rsa = RSA.Create(2048);
        using var made = new CertificateRequest("CN=eaccess.play.net, O=Simutronics Corp.", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            .CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        using var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var received = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = new SslStream(client.GetStream());
            try
            {
                await stream.AuthenticateAsServerAsync(certificate);
                return await stream.ReadAsync(new byte[100]);
            }
            catch (Exception)
            {
                return 0;
            }
        });

        using var connection = new TcpClient();
        await connection.ConnectAsync((IPEndPoint)listener.LocalEndpoint);
        var problem = await Assert.ThrowsAsync<InvalidOperationException>(() => SimuAuthClient.SecureAsync(connection.GetStream(), CancellationToken.None));

        Assert.Contains("password was not sent", problem.Message);
        Assert.Equal(0, await received.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData("A\tMYACCOUNT\tKEY\t0123SESSION\tJohn Q Player\n")]
    [InlineData("L\tOK\tGAMEHOST=example\tKEY=0123SESSION\tGAMEPORT=1\n")]
    [InlineData("C\t1\t1\t1\t1\tW_MyAccount_000\tAnn\n")]
    public void The_log_hides_the_account_its_owner_and_keys(string reply)
    {
        var logged = SimuAuthClient.SanitizeResponse(reply, "MYACCOUNT");

        Assert.DoesNotContain("SESSION", logged);
        Assert.DoesNotContain("John", logged);
        Assert.DoesNotContain("MYACCOUNT", logged, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_log_keeps_the_reason_a_login_failed() =>
        Assert.Contains("PASSWORD", SimuAuthClient.SanitizeResponse("A\tMYACCOUNT\tPASSWORD\n", "MYACCOUNT"));

    [Fact]
    public void A_password_longer_than_the_servers_key_is_explained()
    {
        var problem = Assert.Throws<InvalidOperationException>(() => SimuAuthClient.ObfuscatePassword(new string('x', 40), new string('k', 32)));
        Assert.Contains("too long", problem.Message);
    }

    [Fact]
    public void Characters_are_read_and_an_empty_list_is_fine()
    {
        Assert.Equal([("W_A_000", "Ann"), ("W_A_001", "Bob")], SimuAuthClient.ParseCharacters("C\t2\t16\t1\t1\tW_A_000\tAnn\tW_A_001\tBob\n"));
        Assert.Empty(SimuAuthClient.ParseCharacters("C\t0\t0\t0\t0\n"));
        Assert.Empty(SimuAuthClient.ParseCharacters("X\tPROBLEM\n"));
    }

    [Fact]
    public async Task A_character_split_between_two_reads_arrives_whole()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var text = new System.Text.StringBuilder();
        var closed = new TaskCompletionSource();
        await using var game = new SimuGameClient();
        game.ChunkReceived += chunk => text.Append(chunk);
        game.Disconnected += () => closed.TrySetResult();
        var connecting = game.ConnectAsync("127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port, "KEY", CancellationToken.None);
        using (var server = await listener.AcceptTcpClientAsync())
        {
            server.NoDelay = true;
            foreach (var part in System.Text.Encoding.UTF8.GetBytes("é—ü 😀 ok"))
            {
                server.GetStream().WriteByte(part);
                await Task.Delay(15);
            }

            await connecting;
        }

        await closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("é—ü 😀 ok", text.ToString());
    }

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void Through_Lich_is_never_on_without_a_Lich()
    {
        using var login = new Ironmantle.ViewModels.MainWindowViewModel([]);

        Assert.True(login.NeedsLich);
        Assert.False(login.ThroughLich);
        Assert.False(login.HasLich);
    }
}
