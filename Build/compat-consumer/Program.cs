using Microsoft.FSharp.Core;
using Ranvier;
using Ranvier.Elmish;
using Ranvier.Query;

using var graph = new Graph();
using var scope = graph.Activate();
var app = MvuModule.create(0, FuncConvert.FromFunc<int, int, int>((message, model) => model + message));
var count = app.Select(FuncConvert.FromFunc<int, int>(model => model));
app.Dispatch(2);
if (app.Model != 2 || count.Value != 2) throw new System.Exception("MVU dispatch or selector failed");
using var client = new QueryClient(graph);
var numbers = client.Define(System.Collections.Generic.EqualityComparer<int>.Default,
    FuncConvert.FromFunc<int, System.Threading.CancellationToken, System.Threading.Tasks.Task<int>>((key, token) => System.Threading.Tasks.Task.FromResult(key)));
using var query = numbers.Acquire(7);
if (query.Value != 7) throw new System.Exception("Query package failed");
System.Console.WriteLine("Package consumer runs with FSharp.Core 8.0.100");
