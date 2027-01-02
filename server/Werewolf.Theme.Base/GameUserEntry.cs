using Werewolf.User;

namespace Werewolf.Theme;

public class GameUserEntry
{
    private Character? character;

    /// <summary>The current role of the user; <c>null</c> without a game or as a guest.</summary>
    public Character? Character
    {
        get => character;
        set
        {
            if (value is not null)
                value.Player = Player;
            character = value;
        }
    }

    /// <summary>The handle of this user as a player: it stays the same when the role changes.</summary>
    public Player Player { get; }

    private readonly List<Type> rolePath = [];

    /// <summary>
    /// The roles of the user in the current (or last) game in their order: the dealt role first,
    /// then every role change. The last one is the current role.
    /// </summary>
    public IReadOnlyList<Type> RolePath
    {
        get
        {
            lock (rolePath)
                return [.. rolePath];
        }
    }

    /// <summary>Starts the role path of a game with the dealt role (none without a role).</summary>
    internal void StartRolePath()
    {
        lock (rolePath)
        {
            rolePath.Clear();
            if (character is not null)
                rolePath.Add(character.GetType());
        }
    }

    internal void AddToRolePath(Type role)
    {
        lock (rolePath)
            rolePath.Add(role);
    }

    public UserInfo User { get; set; }

    public int ConnectionChanged { get; private set; }

    public bool IsOnline => connections > 0;

    public bool WasOnlineOnce { get; private set; }

    private int connections;
    private readonly object connectionLock = new object();

    public DateTime LastConnectionUpdate { get; private set; }


    public Labels.LabelCollection<Labels.IGameUserEntryEffect> Effects { get; } = new();

    public GameUserEntry(UserInfo user)
    {
        User = user;
        Player = new Player(this);
    }

    public void AddConnection()
    {
        lock (connectionLock)
        {
            connections++;
            ConnectionChanged++;
            LastConnectionUpdate = DateTime.UtcNow;
            WasOnlineOnce = true;
        }
    }

    public void RemoveConnection()
    {
        lock (connectionLock)
        {
            connections = Math.Max(0, connections - 1);
            ConnectionChanged++;
            LastConnectionUpdate = DateTime.UtcNow;
        }
    }
}
