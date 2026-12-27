using System.Security.Cryptography;
using System.Text;
using TimeTracker.Core;
using TimeTracker.Data;
using TimeTracker.Services;
using TimeTracker.Services.Spotify;

namespace TimeTracker.Tests;

/// <summary>
/// Covers the PKCE helper functions (RFC 7636) used by the actual OAuth login.
/// The login flow itself (open the browser, wait for the local callback, exchange tokens) cannot
/// be unit-tested sensibly without real Spotify credentials / user interaction - this is
/// the part that has to be correct without network and without secrets.
/// </summary>
public class SpotifyAuthServiceTests
{
    [Fact]
    public void GenerateCodeVerifier_ProducesBase64UrlCharsetOnly()
    {
        var verifier = SpotifyAuthService.GenerateCodeVerifier();

        Assert.Matches("^[A-Za-z0-9_-]+$", verifier);
    }

    [Fact]
    public void GenerateCodeVerifier_LengthWithinRfc7636Bounds()
    {
        // RFC 7636: code_verifier must be 43-128 characters long.
        var verifier = SpotifyAuthService.GenerateCodeVerifier();

        Assert.InRange(verifier.Length, 43, 128);
    }

    [Fact]
    public void GenerateCodeVerifier_IsRandomAcrossCalls()
    {
        var first = SpotifyAuthService.GenerateCodeVerifier();
        var second = SpotifyAuthService.GenerateCodeVerifier();

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void ToCodeChallenge_IsDeterministicForSameVerifier()
    {
        const string verifier = "some-fixed-test-verifier-value-1234567890";

        var challengeA = SpotifyAuthService.ToCodeChallenge(verifier);
        var challengeB = SpotifyAuthService.ToCodeChallenge(verifier);

        Assert.Equal(challengeA, challengeB);
    }

    [Fact]
    public void ToCodeChallenge_MatchesManualSha256Base64UrlComputation()
    {
        const string verifier = "some-fixed-test-verifier-value-1234567890";

        var expectedHash = SHA256.HashData(Encoding.ASCII.GetBytes(verifier));
        var expected = Convert.ToBase64String(expectedHash).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        var actual = SpotifyAuthService.ToCodeChallenge(verifier);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ToCodeChallenge_DoesNotContainBase64UrlUnsafeCharacters()
    {
        var challenge = SpotifyAuthService.ToCodeChallenge(SpotifyAuthService.GenerateCodeVerifier());

        Assert.DoesNotContain('+', challenge);
        Assert.DoesNotContain('/', challenge);
        Assert.DoesNotContain('=', challenge);
    }

    [Fact]
    public void Base64UrlEncode_RoundTripsStandardBase64Padding()
    {
        // 3 bytes -> exactly 4 Base64 characters without padding, a good control case.
        var encoded = SpotifyAuthService.Base64UrlEncode(new byte[] { 1, 2, 3 });

        Assert.DoesNotContain('=', encoded);
    }

    [Theory]
    [InlineData(new byte[] { 0xFB, 0xFF, 0xBF }, "-_-_")] // produces '+' and '/' in standard Base64
    public void Base64UrlEncode_ReplacesUnsafeCharacters(byte[] input, string expected)
    {
        Assert.Equal(expected, SpotifyAuthService.Base64UrlEncode(input));
    }
}
