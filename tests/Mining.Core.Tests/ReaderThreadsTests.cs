using Mining.Core.Pipeline;

namespace Mining.Core.Tests;

/// <summary>The reader work's priority scope (final review I4).</summary>
public class ReaderThreadsTests
{
    [Fact]
    public void Lowered_runs_the_thread_at_the_reader_priority_and_puts_it_back()
    {
        var before = ReaderThreads.Priority;
        ThreadPriority inside = default, after = default, own = default;
        try
        {
            ReaderThreads.Priority = ThreadPriority.BelowNormal;
            var t = new Thread(() =>
            {
                own = Thread.CurrentThread.Priority;
                using (ReaderThreads.Lowered())
                    inside = Thread.CurrentThread.Priority;
                after = Thread.CurrentThread.Priority;
            });
            t.Start();
            Assert.True(t.Join(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            ReaderThreads.Priority = before;
        }

        Assert.Equal(ThreadPriority.Normal, own);
        Assert.Equal(ThreadPriority.BelowNormal, inside);
        Assert.Equal(ThreadPriority.Normal, after);
    }

    [Fact]
    public void At_normal_priority_nothing_changes()
    {
        var before = ReaderThreads.Priority;
        ThreadPriority inside = default;
        try
        {
            ReaderThreads.Priority = ThreadPriority.Normal;
            var t = new Thread(() =>
            {
                Thread.CurrentThread.Priority = ThreadPriority.AboveNormal;
                using (ReaderThreads.Lowered())
                    inside = Thread.CurrentThread.Priority;
            });
            t.Start();
            Assert.True(t.Join(TimeSpan.FromSeconds(10)));
        }
        finally
        {
            ReaderThreads.Priority = before;
        }

        // Normal means "not lowered": a thread keeps whatever priority it has.
        Assert.Equal(ThreadPriority.AboveNormal, inside);
    }
}
