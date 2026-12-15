public class FakePlayerArgsTests
{
    [Fact]
    public void Parses_all_flags()
    {
        var a = FakePlayerArgs.Parse(["--server", "http://localhost:5128", "--room", "TEST", "--name", "Bot", "--discord", "pote"]);
        Assert.Equal(new FakePlayerArgs("http://localhost:5128", "TEST", "Bot", "pote"), a);
    }

    [Fact]
    public void Defaults_to_production_server_room_TEST_and_fake_name()
    {
        var a = FakePlayerArgs.Parse(["--discord", "pote"]);
        Assert.Equal(new FakePlayerArgs("https://lol-proxchat-production.up.railway.app", "TEST", "FakePlayer#TEST", "pote"), a);
    }

    [Theory]
    [InlineData("--room")]
    [InlineData("--bogus", "x")]
    public void Rejects_unknown_flag_or_missing_value(params string[] args)
        => Assert.Throws<ArgumentException>(() => FakePlayerArgs.Parse(args));
}
