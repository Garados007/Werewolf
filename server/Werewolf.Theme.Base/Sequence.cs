namespace Werewolf.Theme;

public abstract class Sequence
{
    public int Step { get; private set; }

    public abstract int MaxStep { get; }

    public bool Active { get; private set; } = true;

    /// <summary>
    /// Executes the next step. Normal steps run one per call: the game waits (game master or auto
    /// continue) before the next one. An auto step runs together with the step after it, and if
    /// it is the last step the sequence ends in the same call.
    /// </summary>
    public virtual void Continue(GameRoom game)
    {
        while (Active)
        {
            if (Step >= MaxStep)
            {
                Stop();
                return;
            }
            var auto = IsAutoStep(Step);
            RunStep(game, auto);
            if (!auto)
                return;
        }
    }

    /// <summary>
    /// Executes the next steps as long as they are auto steps. Normal steps are not executed. If
    /// the last step was an auto step the sequence ends.
    /// </summary>
    public void ContinueAutoSteps(GameRoom game)
    {
        while (Active && Step < MaxStep && IsAutoStep(Step))
        {
            RunStep(game, true);
            if (Step >= MaxStep)
                Stop();
        }
    }

    private void RunStep(GameRoom game, bool auto)
    {
        var previous = game.RunningAutoStep;
        if (auto)
            game.RunningAutoStep = this;
        try
        {
            ExecuteStep(game, Step);
        }
        finally
        {
            game.RunningAutoStep = previous;
        }
        Next();
    }

    /// <summary>
    /// Executes the code of the step with the index <paramref name="step"/>.
    /// </summary>
    protected virtual void ExecuteStep(GameRoom game, int step)
    {
    }

    /// <summary>
    /// An auto step only does bookkeeping. It runs without waiting and is not shown to the
    /// players.
    /// </summary>
    public virtual bool IsAutoStep(int step)
        => false;

    public abstract string Name { get; }

    public string? StepName => GetName(Step - 1);

    /// <summary>
    /// The sequence has only auto steps and is not shown to the players.
    /// </summary>
    public bool IsHidden
        => MaxStep > 0 && Enumerable.Range(0, MaxStep).All(IsAutoStep);

    /// <summary>
    /// The number of executed steps without auto steps.
    /// </summary>
    public int VisibleStep
        => Enumerable.Range(0, Math.Min(Step, MaxStep)).Count(x => !IsAutoStep(x));

    /// <summary>
    /// The number of steps without auto steps.
    /// </summary>
    public int VisibleMaxStep
        => Enumerable.Range(0, MaxStep).Count(x => !IsAutoStep(x));

    /// <summary>
    /// The name of the last executed step that is not an auto step.
    /// </summary>
    public string? VisibleStepName
    {
        get
        {
            for (int i = Math.Min(Step, MaxStep) - 1; i >= 0; --i)
                if (!IsAutoStep(i))
                    return GetName(i);
            return null;
        }
    }

    protected abstract string? GetName(int step);

    protected void Next()
    {
        Step++;
    }

    protected void Stop()
    {
        Active = false;
    }

    public virtual void WriteMeta(System.Text.Json.Utf8JsonWriter writer, GameRoom game, User.UserInfo target)
    {

    }
}
