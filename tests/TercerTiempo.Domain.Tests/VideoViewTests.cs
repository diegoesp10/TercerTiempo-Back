using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Domain.Tests;

public class VideoViewTests
{
    private static readonly TimeSpan SameViewing = TimeSpan.FromMinutes(30);

    [Fact]
    public void The_first_view_is_one_time_with_the_same_first_and_last_moment()
    {
        var view = MatchVideoView.First(Guid.NewGuid(), new VideoViewer(Guid.NewGuid(), Guid.NewGuid(), null, null), viaPass: false, TestData.Now);

        Assert.Equal(1, view.Times);
        Assert.Equal(TestData.Now, view.FirstViewedAt);
        Assert.Equal(TestData.Now, view.LastViewedAt);
    }

    [Fact]
    public void Watching_again_within_the_same_viewing_moves_the_last_time_but_is_not_one_more()
    {
        var view = MatchVideoView.First(Guid.NewGuid(), new VideoViewer(Guid.NewGuid(), null, Guid.NewGuid(), null), viaPass: false, TestData.Now);

        Assert.False(view.Again(viaPass: true, TestData.Now.AddMinutes(20), SameViewing));
        Assert.Equal(1, view.Times);
        Assert.Equal(TestData.Now.AddMinutes(20), view.LastViewedAt);
        Assert.True(view.ViaPass);

        // La media hora va desde la última vez: seguir viéndolo a ratos sigue siendo la misma vez.
        Assert.False(view.Again(viaPass: true, TestData.Now.AddMinutes(45), SameViewing));
        Assert.True(view.Again(viaPass: false, TestData.Now.AddMinutes(80), SameViewing));
        Assert.Equal(2, view.Times);
        Assert.Equal(TestData.Now, view.FirstViewedAt);
        Assert.False(view.ViaPass);
    }

    [Fact]
    public void A_view_late_in_arriving_never_moves_the_last_time_backwards()
    {
        var view = MatchVideoView.First(Guid.NewGuid(), new VideoViewer(Guid.NewGuid(), null, null, Guid.NewGuid()), viaPass: false, TestData.Now);

        view.Again(viaPass: false, TestData.Now.AddMinutes(-5), SameViewing);

        Assert.Equal(TestData.Now, view.LastViewedAt);
        Assert.Equal(1, view.Times);
    }

    [Fact]
    public void A_view_belongs_to_exactly_one_account_profile()
    {
        Assert.Throws<ArgumentException>(() => MatchVideoView.First(Guid.NewGuid(), new VideoViewer(Guid.NewGuid(), null, null, null), false, TestData.Now));
        Assert.Throws<ArgumentException>(() =>
            MatchVideoView.First(Guid.NewGuid(), new VideoViewer(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null), false, TestData.Now));
    }
}
