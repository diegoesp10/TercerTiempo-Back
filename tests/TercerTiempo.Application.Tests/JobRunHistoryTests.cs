using Microsoft.EntityFrameworkCore;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Jobs;
using TercerTiempo.Infrastructure.Jobs;
using TercerTiempo.Infrastructure.RealData;

namespace TercerTiempo.Application.Tests;

// En /jobs el administrador marca los errores de una ejecución como vistos o solucionados, o la borra. Las descargas
// guardan su historial en la base de datos reales y los demás trabajos en la del entorno; /jobs las enseña juntas.
public class JobRunHistoryTests(JobSqlFixture fixture) : IClassFixture<JobSqlFixture>
{
    private const string AdvertError = "'<' is an invalid start of a value. LineNumber: 0 | BytePositionInLine: 0.";

    [LocalSqlFact]
    public async Task Errors_are_marked_in_whichever_database_holds_the_run_and_can_be_left_pending_again()
    {
        await fixture.Reset();
        var download = await AddRun(realData: true, JobNames.FootballData);
        var local = await AddRun(realData: false, JobNames.VideoAnalysis);
        var history = fixture.RunHistory();

        Assert.Equal(2, await history.ReviewAsync([download, local], JobErrorsReview.Solved, default));
        Assert.Equal(JobErrorsReview.Solved, (await Run(realData: true, download)).ErrorsReview);
        Assert.NotNull((await Run(realData: false, local)).ErrorsReviewedAt);

        Assert.Equal(1, await history.ReviewAsync([download], null, default));
        var pending = await Run(realData: true, download);
        Assert.Null(pending.ErrorsReview);
        Assert.Null(pending.ErrorsReviewedAt);
        Assert.Equal(AdvertError, pending.Errors);
    }

    [LocalSqlFact]
    public async Task Runs_that_are_no_longer_in_the_history_are_not_counted()
    {
        await fixture.Reset();

        Assert.Equal(0, await fixture.RunHistory().ReviewAsync([Guid.NewGuid()], JobErrorsReview.Seen, default));
    }

    [LocalSqlFact]
    public async Task A_finished_run_is_deleted_but_one_still_running_is_kept()
    {
        await fixture.Reset();
        var failed = await AddRun(realData: true, JobNames.FootballData);
        var running = await AddRun(realData: false, JobNames.VideoAnalysis, JobRunStatus.Running);
        var history = fixture.RunHistory();

        Assert.Equal(JobRunRemoval.Deleted, await history.DeleteAsync(failed, default));
        Assert.Equal(JobRunRemoval.NotFound, await history.DeleteAsync(failed, default));
        Assert.Equal(JobRunRemoval.StillRunning, await history.DeleteAsync(running, default));
        Assert.Equal(JobRunStatus.Running, (await Run(realData: false, running)).Status);
    }

    private async Task<Guid> AddRun(bool realData, string job, string status = JobRunStatus.Failed)
    {
        using var ambient = realData ? RealDataAmbient.Enter() : null;
        await using var db = fixture.Db();
        var run = new JobRun { Id = Guid.CreateVersion7(), Job = job, Status = status, StartedAt = DateTimeOffset.UtcNow, Errors = AdvertError };
        db.Add(run);
        await db.SaveChangesAsync();
        return run.Id;
    }

    private async Task<JobRun> Run(bool realData, Guid id)
    {
        using var ambient = realData ? RealDataAmbient.Enter() : null;
        await using var db = fixture.Db();
        return await db.Set<JobRun>().AsNoTracking().SingleAsync(r => r.Id == id);
    }
}

public class JobRunHistoryHandlerTests
{
    [Fact]
    public async Task Marking_runs_that_are_no_longer_in_the_history_says_so()
    {
        var handler = new ReviewJobRunsHandler(new FakeHistory(updated: 0));

        await Assert.ThrowsAsync<NotFoundException>(() => handler.Handle(new ReviewJobRunsCommand([Guid.NewGuid()], JobErrorsReview.Seen), default));
    }

    [Fact]
    public async Task Marking_returns_how_many_runs_were_marked()
    {
        var handler = new ReviewJobRunsHandler(new FakeHistory(updated: 2));

        var reviewed = await handler.Handle(new ReviewJobRunsCommand([Guid.NewGuid(), Guid.NewGuid()], JobErrorsReview.Solved), default);

        Assert.Equal(2, reviewed.Updated);
    }

    [Theory]
    [InlineData(JobRunRemoval.NotFound, typeof(NotFoundException))]
    [InlineData(JobRunRemoval.StillRunning, typeof(ConflictException))]
    public async Task Delete_problems_become_coded_errors(JobRunRemoval removal, Type expected)
    {
        var handler = new DeleteJobRunHandler(new FakeHistory(removal: removal));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => handler.Handle(new DeleteJobRunCommand(Guid.NewGuid()), default));

        Assert.IsType(expected, error);
    }

    [Theory]
    [InlineData("seen", true)]
    [InlineData("solved", true)]
    [InlineData(null, true)]
    [InlineData("deleted", false)]
    [InlineData("Seen", false)]
    public void Errors_are_only_seen_solved_or_pending(string? review, bool valid) =>
        Assert.Equal(valid, new ReviewJobRunsValidator().Validate(new ReviewJobRunsCommand([Guid.NewGuid()], review)).IsValid);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(ReviewJobRunsValidator.MaxRuns, true)]
    [InlineData(ReviewJobRunsValidator.MaxRuns + 1, false)]
    public void Up_to_two_hundred_runs_at_a_time(int runs, bool valid)
    {
        var ids = Enumerable.Range(0, runs).Select(_ => Guid.NewGuid()).ToList();

        Assert.Equal(valid, new ReviewJobRunsValidator().Validate(new ReviewJobRunsCommand(ids, JobErrorsReview.Seen)).IsValid);
    }

    private sealed class FakeHistory(int updated = 0, JobRunRemoval removal = JobRunRemoval.Deleted) : IJobRunHistory
    {
        public Task<int> ReviewAsync(IReadOnlyCollection<Guid> runIds, string? review, CancellationToken cancellationToken) => Task.FromResult(updated);

        public Task<JobRunRemoval> DeleteAsync(Guid runId, CancellationToken cancellationToken) => Task.FromResult(removal);
    }
}
