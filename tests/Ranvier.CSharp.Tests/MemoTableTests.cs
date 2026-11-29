using System;
using System.Collections.Generic;
using Ranvier;
using Ranvier.CSharp;
using Xunit;
using static Ranvier.CSharp.Reactive;

namespace CSharpCallers;

public sealed record StampPayload(int Id, int Version, string Label);

public class MemoTableTests
{
    [Fact]
    public void MemoTableByStampPreservesCutoffAcrossPayloadEviction()
    {
        using var graph = new Graph();
        graph.Run(() =>
        {
            var scale = Signal(10);
            var effectRuns = 0;
            var latestLabel = "";

            using var table = MemoTableByStamp<int, StampPayload, int>(
                maxEntries: 1,
                stampOf: p => p.Version,
                compute: k => new StampPayload(k, (k + scale.Value) % 10, $"k{k}:{scale.Value}"));

            Effect(() =>
            {
                effectRuns++;
                latestLabel = table.Get(1).Label;
            });

            Assert.Equal(1, effectRuns);
            Assert.Equal("k1:10", latestLabel);

            // Evict key 1's payload while keeping its stamp (1) resident on the slot.
            Assert.Equal("k2:10", table.Get(2).Label);
            Assert.Equal(1, table.ResidentCount);
            Assert.Equal(2, table.SlotCount);

            // (1 + 20) % 10 == 1 -> stamp unchanged across eviction, downstream effect stays asleep!
            scale.Value = 20;
            Assert.Equal(1, effectRuns);

            // (1 + 24) % 10 == 5 -> stamp changed, downstream effect wakes!
            scale.Value = 24;
            Assert.Equal(2, effectRuns);
            Assert.Equal("k1:24", latestLabel);
        });
    }

    [Fact]
    public void WeightedCycleRecoveryAndPassiveDisposeWorkFromCSharp()
    {
        using var graph = new Graph();
        graph.Run(() =>
        {
            var active = Signal(true);
            MemoTable<string, int>? table = null;
            table = MemoTableWeighted<string, int>(
                maxWeight: 10L,
                weigh: v => v,
                compute: k => active.Value ? table!.Get(k) + 1 : k.Length,
                keyComparer: StringComparer.OrdinalIgnoreCase,
                maxDormantNodes: 2,
                onCycle: _ => 40);

            Assert.Equal(41, table.Get("Hello"));
            Assert.Equal(41, table.Get("hELLo"));
            Assert.Equal(1, table.SlotCount);
            // Weight 41 > maxWeight 10 -> oversized item returned directly without entering LRU (R5).
            Assert.Equal(0, table.ResidentCount);
            Assert.Equal(0L, table.TotalWeight);

            active.Value = false;
            Assert.Equal(5, table.Get("hello"));
            Assert.Equal(1, table.ResidentCount);
            Assert.Equal(5L, table.TotalWeight);

            Assert.True(table.TryRead("hello").IsReady);
            Assert.True(table.TryGetValue("hello", out var existingVal) && existingVal == 5);
            Assert.False(table.TryGetValue("uncreated", out _));
            table.Dispose();
            Assert.True(table.IsDisposed);
            Assert.Throws<ObjectDisposedException>(() => table.Get("hello"));
        });
    }

    [Fact]
    public void CycleWithoutRecoveryRaisesCycleDetectedException()
    {
        using var graph = new Graph();
        graph.Run(() =>
        {
            MemoTable<int, int>? table = null;
            table = MemoTable<int, int>(4, k => table!.Get(k) + 1);

            var ex = Assert.Throws<CycleDetectedException>(() => table.Get(7));
            Assert.Equal(7, ex.Key);
            Assert.True(table.TryRead(7).IsFailed);
        });
    }

    [Fact]
    public void ReadOnlySignalExposesReadsWithoutWriteSurface()
    {
        using var graph = new Graph();
        graph.Run(() =>
        {
            var sig = Signal(10);
            ReadOnlySignal<int> ro = sig.AsReadOnly();
            var derived = Memo(() => ro.Value * 2);

            Assert.Equal(10, ro.Value);
            Assert.Equal(10, ro.Peek);
            Assert.True(ro.TryValue.IsReady);
            Assert.Equal(20, derived.Value);

            sig.Value = 15;
            Assert.Equal(15, ro.Value);
            Assert.Equal(30, derived.Value);
        });
    }
}
