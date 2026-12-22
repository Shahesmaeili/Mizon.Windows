using Mizon.Windows.Features.Music.Playback;
using Mizon.Windows.Shared.Composition;
using System.Diagnostics;

namespace Mizon.Windows.Features.Music.Details;

// Bind the production transport presentation to a controllable audio fade.
public partial class MusicPageViewModel
{
    private readonly FadePlayer _audioPlayerService = new();
    private Guid _musicPublicId = Guid.NewGuid();
    private bool IsPlaying => _audioPlayerService.Playing;
    private readonly List<bool> _visualChanges = [];
    private void OnPropertyChanged(string _) => _visualChanges.Add(IsTransportVisuallyPlaying);
    private void UpdateTrackPlaybackPresentation() => RefreshTransportPresentation();

    internal static async Task CheckTransportMotionAsync()
    {
        var vm = new MusicPageViewModel();
        var track = vm._musicPublicId;
        vm.RefreshTransportPresentation();
        var pause = vm.SetCurrentTrackPlayStateAsync(track, false);
        Require(vm.IsPlaying && !vm.IsTransportVisuallyPlaying && !pause.IsCompleted);
        vm.RefreshTransportPresentation();
        Require(vm._visualChanges.SequenceEqual([true, false]));
        vm._audioPlayerService.Finish.SetResult(false);
        await pause;
        Require(!vm.IsPlaying && !vm.IsTransportVisuallyPlaying);

        vm._audioPlayerService.Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = vm.SetCurrentTrackPlayStateAsync(track, true);
        Require(!vm.IsPlaying && vm.IsTransportVisuallyPlaying);
        vm._audioPlayerService.Finish.SetCanceled();
        try { await resume; throw new InvalidOperationException("The interrupted resume succeeded."); }
        catch (OperationCanceledException) { }
        Require(!vm.IsTransportVisuallyPlaying);

        vm._audioPlayerService.Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var switched = vm.SetCurrentTrackPlayStateAsync(track, true);
        vm._musicPublicId = Guid.NewGuid();
        vm.RefreshTransportPresentation();
        Require(!vm.IsTransportVisuallyPlaying);
        vm._audioPlayerService.Finish.SetResult(false);
        await switched;

        var destination = Guid.NewGuid();
        var intermediateState = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handoff = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        vm._audioPlayerService.Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var playing = vm.SetCurrentTrackPlayStateAsync(vm._musicPublicId, true);
        vm._audioPlayerService.Finish.SetResult(true);
        await playing;
        vm._visualChanges.Clear();
        vm._audioPlayerService.Finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var advance = vm.PresentPlaylistPlaybackAsync(destination, async () =>
        {
            vm._musicPublicId = destination;
            vm.RefreshTransportPresentation();
            await vm._audioPlayerService.PauseAsync();
            vm.RefreshTransportPresentation();
            intermediateState.SetResult();
            return await handoff.Task;
        });
        Require(vm.IsTransportVisuallyPlaying && vm._visualChanges.Count == 0);
        vm._audioPlayerService.Finish.SetResult(false);
        await intermediateState.Task;
        Require(!vm.IsPlaying && vm.IsTransportVisuallyPlaying && vm._visualChanges.Count == 0);
        handoff.SetResult(false);
        Require(!await advance);
        Require(!vm.IsTransportVisuallyPlaying && vm._visualChanges.SequenceEqual([false]));

        var animation = new MorphingGeometryTransition();
        var duration = MusicTransportMotion.TransitionDuration;
        animation.Retarget(true, 0);
        Require(!animation.Advance(Stopwatch.Frequency / 4, duration) && Math.Abs(animation.Progress - 0.5f) < 0.001f);
        animation.Retarget(false, Stopwatch.Frequency / 4);
        Require(!animation.Advance(Stopwatch.Frequency / 4, duration) && Math.Abs(animation.Progress - 0.5f) < 0.001f);
        Require(!animation.Advance(Stopwatch.Frequency / 2, duration) && Math.Abs(animation.Progress - 0.25f) < 0.001f);
        Require(animation.Advance(Stopwatch.Frequency, duration) && animation.Progress == 0f);
        animation.Retarget(true, Stopwatch.Frequency);
        animation.Complete();
        Require(animation.Progress == 1f);
        Console.WriteLine("Passed transport intent during fades and playlist handoff, failure rollback, reversible morph and reduced motion.");
    }

    private static void Require(bool condition, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(condition))] string? message = null)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class FadePlayer
    {
        internal bool Playing { get; private set; } = true;
        internal TaskCompletionSource<bool> Finish { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal async Task PauseAsync() => Playing = await Finish.Task;
        internal async Task ResumeAsync() => Playing = await Finish.Task;
    }
}
