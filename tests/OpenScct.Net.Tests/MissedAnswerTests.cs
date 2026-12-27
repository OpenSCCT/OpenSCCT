using System;
using System.Threading.Tasks;
using OpenScct.Net.Discovery;
using Xunit;

namespace OpenScct.Net.Tests;

/// <summary>What the crash log leaves out: a request to the master server that nobody waits for any more.</summary>
public sealed class MissedAnswerTests
{
    [Fact]
    public void ATimeoutOrACancelledRequestIsNoCrash()
    {
        var timeout = new MasterException("The master server did not answer in time.", 0, new TaskCanceledException());
        Assert.True(MasterException.IsMissedAnswer(new AggregateException(timeout)));
        Assert.True(MasterException.IsMissedAnswer(new AggregateException(new AggregateException(timeout), new OperationCanceledException())));
    }

    [Fact]
    public void EveryOtherFailureStaysACrash()
    {
        var timeout = new MasterException("no answer");
        Assert.False(MasterException.IsMissedAnswer(new AggregateException(timeout, new InvalidOperationException())));
        Assert.False(MasterException.IsMissedAnswer(new AggregateException(new NullReferenceException())));
        Assert.False(MasterException.IsMissedAnswer(new AggregateException()));
        Assert.False(MasterException.IsMissedAnswer(null));
    }
}
