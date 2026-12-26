using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ironmantle.Services;

namespace Ironmantle.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly HttpListener _server = new();
    private readonly byte[] _installer = Encoding.UTF8.GetBytes("pretend installer");
    private string _tag = "v99.0.0";
    private string _sum;

    public UpdateTests()
    {
        _sum = Convert.ToHexStringLower(SHA256.HashData(_installer));
        _server.Prefixes.Add($"http://127.0.0.1:{Setup.UpdatePort}/");
        _server.Start();
        _ = ServeAsync();
    }

    public void Dispose() => _server.Close();

    private async Task ServeAsync()
    {
        while (_server.IsListening)
        {
            try
            {
                var context = await _server.GetContextAsync();
                var answer = context.Request.Url!.AbsolutePath == "/latest" ? Release() : _installer;
                await context.Response.OutputStream.WriteAsync(answer);
                context.Response.Close();
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
            {
                return;
            }
        }
    }

    private byte[] Release() => JsonSerializer.SerializeToUtf8Bytes(new
    {
        tag_name = _tag,
        body = "Notes",
        assets = new[] { new { name = $"Ironmantle-{_tag[1..]}.msi", size = _installer.Length, digest = "sha256:" + _sum } }
    });

    [Fact]
    public async Task A_newer_version_is_offered_and_its_installer_checked()
    {
        var offer = await AppUpdates.CheckAsync(force: true, CancellationToken.None);
        Assert.Equal("99.0.0", offer?.Version);

        var path = await AppUpdates.FetchInstallerAsync(offer!.Installer!, _ => { }, CancellationToken.None);
        Assert.Equal(_installer, File.ReadAllBytes(path));
        File.Delete(path);
    }

    [Theory]
    [InlineData("0.0.1")]
    [InlineData(null)]
    public async Task This_version_and_older_ones_are_not_offered(string? version)
    {
        _tag = "v" + (version ?? AppUpdates.Version);
        Assert.Null((await AppUpdates.CheckAsync(force: true, CancellationToken.None))?.Installer);
    }

    [Fact]
    public async Task An_installer_that_is_not_the_published_one_is_refused_and_not_kept()
    {
        _sum = new string('0', 64);
        var offer = await AppUpdates.CheckAsync(force: true, CancellationToken.None);

        await Assert.ThrowsAnyAsync<Exception>(() => AppUpdates.FetchInstallerAsync(offer!.Installer!, _ => { }, CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(AppPaths.Root, "updates", offer!.Installer!.Name)));
    }

    [Theory]
    [InlineData("Creatures/kobold/idle.png", true)]
    [InlineData("../outside.png", false)]
    [InlineData("Creatures/../../outside.png", false)]
    [InlineData(@"Creatures\..\outside.png", false)]
    [InlineData("C:/outside.png", false)]
    [InlineData("Creatures/evil.exe", false)]
    [InlineData("Creatures/evil.dll", false)]
    public void Artwork_stays_in_the_library_and_is_never_a_program(string name, bool allowed)
    {
        var list = new ArtList(1, [new ArtPack("art-1.zip", "v1.0.0", 1, _sum)], new() { [name] = new ArtFile(_sum, 1, "art-1.zip") });
        var problem = Record.Exception(() => AppUpdates.CheckList(list));
        Assert.Equal(allowed, problem is null);
    }
}
