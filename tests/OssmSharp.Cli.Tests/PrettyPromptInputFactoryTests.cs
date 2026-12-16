using AwesomeAssertions;
using FastMoq;
using FastMoq.Extensions;
using FastMoq.Providers;
using FastMoq.Providers.MoqProvider;
using Moq;
using PrettyPrompt;
using Xunit;

namespace OssmSharp.Cli.Tests;

public sealed class PrettyPromptInputFactoryTests : MockerTestBase<object>, IAsyncDisposable
{
    private int constructions;

    protected override Action<Mocker> SetupMocksAction => mocks =>
        mocks
        .GetOrCreateMock<IPrompt>()
        .AsMoq()
        .Setup(prompt => prompt.ReadLineAsync())
        .ReturnsAsync(new PromptResult(true, string.Empty, default));

    protected override Func<Mocker, object> CreateComponentAction => mocks => new PrettyPromptInput(() =>
    {
        constructions++;
        return mocks.GetOrCreateMock<IPrompt>().Instance;
    });

    private new PrettyPromptInput Component => (PrettyPromptInput)base.Component;

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Component.DisposeAsync();
        }
        finally
        {
            base.Dispose();
        }
    }

    [Fact]
    public async Task ConstructsPromptOnFirstRead()
    {
        constructions.Should().Be(0);

        await Component.ReadAsync(TestContext.Current.CancellationToken);

        constructions.Should().Be(1);
        Mocks.Verify<IPrompt>(prompt => prompt.ReadLineAsync(), TimesSpec.Once);
    }

    [Fact]
    public void UsesAbsoluteXdgStateHomeWhenConfigured()
    {
        var xdgRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "custom-xdg-state"));
        var home = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "user-home"));

        var result = PrettyPromptInput.ResolveHistoryDirectory(xdgRoot, home);

        result.Should().Be(Path.Combine(xdgRoot, "OssmSharp"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("relative/state")]
    public void FallsBackToHomeLocalStateWhenXdgStateHomeIsUnsetOrRelative(string? xdgStateHome)
    {
        var home = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "user-home"));

        var result = PrettyPromptInput.ResolveHistoryDirectory(xdgStateHome, home);

        result.Should().Be(Path.Combine(home, ".local", "state", "OssmSharp"));
    }
}
