using System.Globalization;
using Fuju;

namespace Kitchen.Core;

/// <summary>
/// The stand-in for tcode: it runs a short scripted round so the whole interface — bubble, traffic light, flow
/// screen, fork — can be used and judged before a real controller is wired in. Replacing it means implementing
/// <see cref="Start"/>, <see cref="Steer"/> and <see cref="Abort"/> against tcode-headless.
/// </summary>
public sealed class MockEngine
{
    private readonly AppState _state;
    private CancellationTokenSource? _cts;

    public MockEngine(AppState state) => _state = state;

    /// <summary>Whether a round is in flight.</summary>
    public bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;

    /// <summary>Starts a round for a goal key from the string table.</summary>
    public void Start(string goalKey)
    {
        StartCustom(I18n.T(goalKey));
    }

    /// <summary>Starts a round with an explicit human-readable goal line.</summary>
    public void StartCustom(string goalText)
    {
        Abort();
        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = RunAsync(goalText, cts.Token);
    }

    /// <summary>Stops the round where it is.</summary>
    public void Abort()
    {
        _cts?.Cancel();
        _cts = null;
        _state.Running = false;
        _state.Traffic = TrafficLight.Green;
        _state.YellowProgress = 0f;
        _state.Bubble = string.Empty;
    }

    /// <summary>Hands the run a sentence from the user without stopping it.</summary>
    public void Steer(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        _state.Bubble = text;
    }

    /// <summary>Takes the waiting yellow light: allow it, or stop the run.</summary>
    public void ResolveYellow(bool allow)
    {
        if (allow)
        {
            _state.Traffic = TrafficLight.Green;
            _state.YellowProgress = 0f;
            return;
        }

        Abort();
    }

    /// <summary>Forks from a step: a new round that starts from the same goal.</summary>
    public void Fork(StepNode step)
    {
        _state.ScreenIndex = 0;
        AddStepCard(step);
        Start("mock.goal.fix");
    }

    private void AddStepCard(StepNode step)
    {
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        _state.AddCard(CardSource.Step, step.Id, step.Title, I18n.T("common.round", step.Round), 320, 160);
    }

    private async Task RunAsync(string goal, CancellationToken token)
    {
        _state.Goal = goal;
        _state.Running = true;
        _state.Traffic = TrafficLight.Green;
        _state.Bubble = I18n.T("bubble.goal", goal);

        var round = new RoundInfo { Index = _state.Rounds.Count + 1, Goal = goal };
        _state.Rounds.Add(round);

        try
        {
            await EmitAsync(round, I18n.T("step.think"), "planner", token, 700);

            _state.Bubble = I18n.T("bubble.sub", I18n.T("step.scan", 142, 3));
            await EmitAsync(round, I18n.T("step.scan", 142, 3), @"D:\assets\brutalist", token, 1100);

            await EmitAsync(round, I18n.T("step.read", "brutalist/tex_04.png"), "image", token, 700);

            // The yellow light: the run is about to touch something outside the goal.
            StepNode? yellow = await EmitAsync(round, I18n.T("step.drift"), I18n.T("traffic.yellow"), token, 300);
            if (yellow is null)
                return;
            yellow.Pacing = TrafficLight.Yellow;
            _state.Traffic = TrafficLight.Yellow;
            _state.Bubble = I18n.T("bubble.blocker", I18n.T("step.drift"));
            if (!await CountdownAsync(token))
                return;

            _state.Traffic = TrafficLight.Green;
            _state.Bubble = I18n.T("bubble.plan", I18n.T("step.edit", "poster.psd"));
            await EmitAsync(round, I18n.T("step.edit", "poster.psd"), "diff +1 -1", token, 1000);

            await EmitAsync(round, I18n.T("step.run", "export preview"), "exit 0", token, 700);
        }
        catch (OperationCanceledException)
        {
            _state.Bubble = string.Empty;
        }
        finally
        {
            if (_state.Running && !token.IsCancellationRequested)
            {
                _state.Bubble = string.Empty;
                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                if (_cts is not null && _cts.Token == token)
                    _cts = null;
            }
        }
    }

    private async Task<bool> CountdownAsync(CancellationToken token)
    {
        const int Steps = 30;
        for (int i = 0; i <= Steps; i++)
        {
            token.ThrowIfCancellationRequested();
            _state.YellowProgress = i / (float)Steps;
            await Task.Delay(100, token);
            if (_state.Traffic != TrafficLight.Yellow)
                return _state.Running;
        }

        _state.YellowProgress = 0f;
        return _state.Running;
    }

    private async Task<StepNode?> EmitAsync(RoundInfo round, string title, string detail, CancellationToken token, int milliseconds)
    {
        var step = new StepNode
        {
            Id = _state.NextId("step"),
            Round = round.Index,
            Title = title,
            Detail = detail,
            Status = StepStatus.Running,
        };
        round.Steps.Add(step);
        _state.StepsVersion++;
        await Task.Delay(milliseconds, token);
        step.Status = StepStatus.Done;
        _state.StepsVersion++;
        return step;
    }
}
