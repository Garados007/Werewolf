using Werewolf.Theme.Labels;

namespace Werewolf.Theme;

public abstract class Phase : ILabelHost<IPhaseLabel>
{
    /// <summary>
    /// The scenes of the phase in their order. A scene runs when the phase reaches it, it belongs to
    /// the game (<see cref="Scene.IsEnabled"/>) and it can run now (<see cref="Scene.CanExecute"/>).
    /// </summary>
    public List<Scene> Scenes { get; } = [];

    public int SceneIndex { get; private set; } = -1;

    public Scene? CurrentScene => SceneIndex < 0 || SceneIndex >= Scenes.Count ? null : Scenes[SceneIndex];

    /// <summary>
    /// Navigates to the next available scene. Returns false if no scene is available for the
    /// current phase. This methods does also the initialization and the exit of each scene.
    /// </summary>
    /// <param name="game">the current game</param>
    /// <returns>true if a scene is available</returns>
    public bool NextScene(GameRoom game)
    {
        // check if already in a scene
        if (SceneIndex >= 0)
        {
            Scenes[SceneIndex].Exit(game);
        }
        for (SceneIndex++; SceneIndex < Scenes.Count; SceneIndex++)
        {
            Serilog.Log.Verbose("Core: Check scene {name}", Scenes[SceneIndex].LanguageId);
            if (Scenes[SceneIndex].IsEnabled(game) && Scenes[SceneIndex].CanExecute(game))
            {
                Scenes[SceneIndex].Init(game);
                return true;
            }
        }
        SceneIndex = -1;
        return false;
    }

    public LabelCollection<IPhaseLabel> Labels { get; } = new();

    public abstract string LanguageId { get; }

    public abstract string BackgroundId { get; }

    public abstract string ColorTheme { get; }

    public abstract Phase? Next(GameRoom game);
}
