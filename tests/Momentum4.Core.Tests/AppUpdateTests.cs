// SPDX-FileCopyrightText: 2026 Ariazonaa
// SPDX-License-Identifier: MIT

using System.Net;
using System.Security.Cryptography;
using Momentum4.Core.Updates;

namespace Momentum4.Core.Tests;

public sealed class AppUpdateTests : IDisposable
{
    private const string Digest = "4e9fac5a222e3ebdb11dbe452500d5182cd5dbb5dd95d01404de68b6a371b1b8";
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "m4-update-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static string Release(string tag = "v1.4.0", string asset = "Momentum4Control-Setup-1.4.0.exe", string size = "50207346", string digest = "\"sha256:" + Digest + "\"") =>
        $$"""
        {"tag_name":"{{tag}}","html_url":"https://evil.invalid/","assets":[
          {"name":"Momentum4Control-1.4.0-portable.zip","size":1,"digest":"sha256:{{Digest}}","browser_download_url":"https://evil.invalid/a"},
          {"name":"{{asset}}","size":{{size}},"digest":{{digest}},"browser_download_url":"https://evil.invalid/b"}]}
        """;

    [Fact]
    public void Release_addresses_are_built_from_the_tag_and_never_taken_from_the_reply()
    {
        var release = AppRelease.Parse(Release());

        Assert.NotNull(release);
        Assert.Equal(new Version(1, 4, 0), release.Version);
        Assert.Equal("https://github.com/Ariazonaa/momentum-control/releases/tag/v1.4.0", release.PageUrl);
        Assert.Equal(
            new AppSetup("https://github.com/Ariazonaa/momentum-control/releases/download/v1.4.0/Momentum4Control-Setup-1.4.0.exe", "Momentum4Control-Setup-1.4.0.exe", 50207346, Digest),
            release.Setup);
    }

    [Theory]
    [InlineData("Momentum4Control-Setup-1.3.0.exe", "50207346", "\"sha256:" + Digest + "\"")] // Datei einer anderen Version
    [InlineData("Momentum4Control-Setup-1.4.0.exe", "50207346", "null")]
    [InlineData("Momentum4Control-Setup-1.4.0.exe", "50207346", "\"md5:abc\"")]
    [InlineData("Momentum4Control-Setup-1.4.0.exe", "50207346", "\"sha256:xyz\"")]
    [InlineData("Momentum4Control-Setup-1.4.0.exe", "0", "\"sha256:" + Digest + "\"")]
    [InlineData("Momentum4Control-Setup-1.4.0.exe", "99999999999", "\"sha256:" + Digest + "\"")]
    [InlineData("Momentum4Control-Setup-1.4.0.exe", "\"50\"", "\"sha256:" + Digest + "\"")]
    public void Release_without_a_verifiable_setup_only_offers_the_page(string asset, string size, string digest)
    {
        var release = AppRelease.Parse(Release(asset: asset, size: size, digest: digest));

        Assert.NotNull(release);
        Assert.Null(release.Setup);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("{}")]
    [InlineData("{\"tag_name\":1}")]
    [InlineData("{\"tag_name\":\"v1.4\"}")]
    [InlineData("{\"tag_name\":\"v1.4.0-beta\"}")]
    [InlineData("{\"tag_name\":\"v1.4.0/../x\"}")]
    [InlineData("{\"tag_name\":\"v99999999999.0.0\"}")]
    public void Unusable_replies_are_rejected(string json) => Assert.Null(AppRelease.Parse(json));

    [Fact]
    public async Task Download_is_verified_and_reports_progress()
    {
        var data = RandomNumberGenerator.GetBytes(300_000);
        var setup = Setup(data);
        var progress = new List<int>();

        var path = await Downloader(data).DownloadAsync(setup, _directory, new SyncProgress(progress.Add), TestContext.Current.CancellationToken);

        Assert.Equal(Path.Combine(_directory, setup.FileName), path);
        Assert.Equal(data, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
        Assert.Equal(100, progress[^1]);
        Assert.Equal(progress.Distinct().Order(), progress);
    }

    [Theory]
    [InlineData(10, 0)] // länger als angekündigt
    [InlineData(-10, 0)] // abgeschnitten
    [InlineData(0, 1)] // gleicher Umfang, anderer Inhalt
    public async Task Download_that_does_not_match_is_deleted(int extra, int flip)
    {
        var data = RandomNumberGenerator.GetBytes(100_000);
        var setup = Setup(data);
        var served = extra < 0 ? data[..^-extra] : [.. data, .. new byte[extra]];
        served[0] ^= (byte)flip;

        await Assert.ThrowsAsync<AppUpdateException>(() => Downloader(served).DownloadAsync(setup, _directory, null, TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Cancelled_download_leaves_no_file()
    {
        var data = RandomNumberGenerator.GetBytes(2_000_000);
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Downloader(data).DownloadAsync(Setup(data), _directory, new SyncProgress(_ => cancel.Cancel()), cancel.Token));

        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "https://release-assets.githubusercontent.com/x")]
    [InlineData(HttpStatusCode.OK, "https://evil.invalid/x")]
    [InlineData(HttpStatusCode.OK, "http://release-assets.githubusercontent.com/x")]
    public async Task Failed_or_foreign_answers_are_refused(HttpStatusCode status, string finalAddress)
    {
        var data = new byte[10];
        var downloader = new AppUpdateDownloader(new HttpClient(new Handler(data, status, finalAddress)));

        await Assert.ThrowsAsync<AppUpdateException>(() => downloader.DownloadAsync(Setup(data), _directory, null, TestContext.Current.CancellationToken));
    }

    private static AppSetup Setup(byte[] data) => new(
        "https://github.com/Ariazonaa/momentum-control/releases/download/v1.4.0/Momentum4Control-Setup-1.4.0.exe",
        "Momentum4Control-Setup-1.4.0.exe", data.Length, Convert.ToHexStringLower(SHA256.HashData(data)));

    private static AppUpdateDownloader Downloader(byte[] data) =>
        new(new HttpClient(new Handler(data, HttpStatusCode.OK, "https://release-assets.githubusercontent.com/x")));

    private sealed class SyncProgress(Action<int> report) : IProgress<int>
    {
        public void Report(int value) => report(value);
    }

    /// <summary>Antwortet wie <see cref="HttpClient"/> nach einer Weiterleitung: <c>RequestMessage</c> trägt die letzte Adresse.</summary>
    private sealed class Handler(byte[] data, HttpStatusCode status, string finalAddress) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StreamContent(new MemoryStream(data)),
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, finalAddress),
            });
    }
}
