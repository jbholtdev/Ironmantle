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
}
