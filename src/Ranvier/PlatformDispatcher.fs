namespace Ranvier

open System.Threading

// Split out of `Platform.fs` for one reason: fantomas cannot merge a file that
// conditionally *declares a type* with one that conditionally binds values

#if !FABLE_COMPILER
/// <summary>
/// Posts inbox drains to a captured <see cref="T:System.Threading.SynchronizationContext"/>.
/// </summary>
/// <remarks>
/// Selected automatically by <c>GraphOptions.Default</c> when <c>SynchronizationContext.Current</c> is non-null at graph
/// construction (WPF, WinForms, Avalonia, MAUI, Blazor).
/// </remarks>
type SynchronizationContextDispatcher(context: SynchronizationContext) =
    /// <summary>The synchronisation context to which inbox drains are posted.</summary>
    member _.Context = context

    interface IGraphDispatcher with
        member _.Post drain =
            context.Post ((fun _ -> drain.Invoke ()), null)
#endif
