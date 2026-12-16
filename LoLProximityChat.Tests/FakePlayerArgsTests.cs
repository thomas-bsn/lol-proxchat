public class FakePlayerArgsTests
{
    [Fact]
    public void Parses_all_flags()
    {
        var a = FakePlayerArgs.Parse(["--server", "http://localhost:5128", "--room", "TEST", "--name", "Bot", "--discord", "pote", "--champion", "Zed", "--team", "ORDER"]);
        Assert.Equal(new FakePlayerArgs("http://localhost:5128", "TEST", "Bot", "pote", "Zed", "ORDER"), a);
    }

    [Fact]
    public void Defaults_to_production_server_room_TEST_and_fake_name()
    {
        var a = FakePlayerArgs.Parse(["--discord", "pote"]);
        Assert.Equal(new FakePlayerArgs("http://localhost:5128", "TEST", "FakePlayer#TEST", "pote"), a);
    }

    [Theory]
    [InlineData("--room")]
    [InlineData("--bogus", "x")]
    public void Rejects_unknown_flag_or_missing_value(params string[] args)
        => Assert.Throws<ArgumentException>(() => FakePlayerArgs.Parse(args));

    [Fact]
    public void Step_moves_closer_along_the_line_to_the_centre_without_overshooting()
    {
        // (4000,4000) → centre (7400,7400) : distance 4808, on se rapproche de 500
        var (x, y) = FakePlayerArgs.Step(4000, 4000, 7400, 7400, -500);
        Assert.Equal(4308, Dist(x, y), 0);
        Assert.Equal(x, y, 3); // reste sur la diagonale

        Assert.Equal((7400f, 7400f), FakePlayerArgs.Step(7300, 7400, 7400, 7400, -500)); // pas de dépassement
    }

    [Fact]
    public void Step_moves_away_even_from_the_centre()
    {
        var (x, y) = FakePlayerArgs.Step(7400, 7400, 7400, 7400, 500);
        Assert.Equal(500, Dist(x, y), 0);
    }

    private static float Dist(float x, float y) => MathF.Sqrt((x - 7400) * (x - 7400) + (y - 7400) * (y - 7400));
}
