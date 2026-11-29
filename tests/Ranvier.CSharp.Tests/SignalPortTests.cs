using System;
using System.Threading;
using Ranvier;
using Ranvier.CSharp;
using Xunit;
using static Ranvier.CSharp.Reactive;

namespace CSharpCallers;

public class SignalPortTests
{
    private static Graph NewManualGraph() =>
        new(GraphOptions.Default.WithDispatcher(new ManualDispatcher()));

    private static void RunOnBackgroundThread(Action work)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true
        };
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            throw failure;
        }
    }

    [Fact]
    public void SignalPostAndPortCoalesceOffThreadBurstsAndSupersedeInline()
    {
        using var graph = NewManualGraph();
        var count = new Signal<int>(graph, 0);
        var port = count.CreatePort();
        Assert.Same(port, count.CreatePort());
        Assert.Same(count, port.Signal);
        Assert.Same(graph, port.Graph);

        RunOnBackgroundThread(() =>
        {
            for (var i = 1; i <= 100; i++)
            {
                count.Post(i);
                port.Post(i + 100);
            }
        });

        Assert.Equal(1, graph.PendingWork);
        Assert.Equal(0, count.Value);

        // Supersede pending off-thread 200 with inline 999 before Pump:
        count.Post(999);
        Assert.Equal(999, count.Value);
        graph.Pump();
        Assert.Equal(999, count.Value);

        // Re-post off-thread and pump:
        RunOnBackgroundThread(() => port.Post(42));
        Assert.Equal(1, graph.PendingWork);
        graph.Pump();
        Assert.Equal(42, count.Value);
    }

    [Fact]
    public void BindSignalToAndBindMemoToBridgeAcrossGraphsFromCSharp()
    {
        using var uiGraph = NewManualGraph();
        var uiRaw = new Signal<int>(uiGraph, 0);
        var uiLabel = new Signal<string>(uiGraph, "");
        var uiLabelPort = uiLabel.CreatePort();

        RunOnBackgroundThread(() =>
        {
            using var workerGraph = NewManualGraph();
            workerGraph.Run(() =>
            {
                var src = Signal(3);
                var derived = Memo(() => $"v={src.Value * 10}");

                BindSignalTo(src, uiRaw);
                derived.BindTo(uiLabelPort);

                src.Value = 7;
            });
        });

        Assert.Equal(2, uiGraph.PendingWork);
        uiGraph.Pump();
        Assert.Equal(7, uiRaw.Value);
        Assert.Equal("v=70", uiLabel.Value);
    }
}
