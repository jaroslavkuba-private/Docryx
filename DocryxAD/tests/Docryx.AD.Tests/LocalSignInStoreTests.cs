using Docryx.AD.Local;

namespace Docryx.AD.Tests;

public sealed class LocalSignInStoreTests : IDisposable
{
    private readonly string dir = Path.Combine(Path.GetTempPath(), "docryx-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Remembers_last_user_and_unlocks_with_pin()
    {
        var store = new LocalSignInStore(dir);
        Assert.Null(store.LastClientId);

        store.Remember("docryx:kuba");
        store.SetPin("docryx:kuba", "s3cret", "1234");

        var again = new LocalSignInStore(dir);
        Assert.Equal("docryx:kuba", again.LastClientId);
        Assert.True(again.HasPin("docryx:kuba"));
        Assert.False(again.HasPin("docryx:other"));
        Assert.Equal(new DocryxCredentials("docryx:kuba", "s3cret"), again.Unlock("docryx:kuba", "1234"));

        // The secret is not stored in plain text.
        Assert.DoesNotContain("s3cret", File.ReadAllText(Path.Combine(dir, "signin.json")), StringComparison.Ordinal);
    }

    [Fact]
    public void Wrong_pins_remove_the_stored_secret()
    {
        var store = new LocalSignInStore(dir);
        store.SetPin("docryx:kuba", "s3cret", "1234");

        for (var left = LocalSignInStore.MaxAttempts - 1; left >= 0; left--)
        {
            var ex = Assert.Throws<WrongPinException>(() => store.Unlock("docryx:kuba", "0000"));
            Assert.Equal(left, ex.RemainingAttempts);
        }

        Assert.False(store.HasPin("docryx:kuba"));
        Assert.Equal("docryx:kuba", store.LastClientId);
    }

    [Theory]
    [InlineData("123", false)]
    [InlineData("1234", true)]
    [InlineData("12ab", false)]
    [InlineData("123456789012", true)]
    [InlineData("1234567890123", false)]
    public void Pin_must_have_4_to_12_digits(string pin, bool valid) =>
        Assert.Equal(valid, LocalSignInStore.IsValidPin(pin));
}
