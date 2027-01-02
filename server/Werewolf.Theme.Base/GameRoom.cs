using System.Collections.Concurrent;
using Werewolf.Theme.Labels;
using Werewolf.User;

namespace Werewolf.Theme;

public class GameRoom : ILabelHost<IGameRoomLabel>
{
    public int Id { get; }

    public uint ExecutionRound { get; private set; }

    public List<Event> Events { get; } = [];

    // Sequences are changed by the game logic and read by event serialization, which runs on
    // thread pool threads (one task per connection). Every access goes through this lock.
    private readonly object sequencesLock = new();
    private readonly List<Sequence> sequences = [];

    /// <summary>
    /// A snapshot of the active sequences (the last one is the current one). Safe to enumerate
    /// from any thread. Use <see cref="AddSequence(Sequence?)"/> and <see cref="Continue(bool)"/>
    /// to change them.
    /// </summary>
    public IReadOnlyList<Sequence> Sequences
    {
        get
        {
            lock (sequencesLock)
                return [.. sequences];
        }
    }

    public ThreadsafeCollection<Voting> Votings { get; } = [];

    public LabelCollection<IGameRoomLabel> Labels { get; } = new();

    /// <summary>
    /// The chat rooms of the running game, besides the chat of the current scene.
    /// </summary>
    public Chats.ChatRooms ChatRooms { get; }

    private UserId leader;
    public UserId Leader
    {
        get => leader;
        set
        {
            SendEvent(new Events.OnLeaderChanged(leader = value));
            // the leader who doesn't play has no seat
            SendEvent(new Events.SeatsChanged());
            // the game master who doesn't play reads every chat: a new leader changes the chats
            SendEvent(new Events.SendChatRooms());
        }
    }

    private Phase? phase;

    public Phase? Phase
    {
        get => phase;
        private set
        {
            phase = value;
            if (value is not null)
                lock (phaseCounts)
                    phaseCounts[value.GetType()] = phaseCounts.GetValueOrDefault(value.GetType()) + 1;
        }
    }

    private readonly Dictionary<Type, int> phaseCounts = [];

    /// <summary>
    /// How many times the game entered a phase of this type, the current one included; also a
    /// phase that was skipped at once because none of its scenes had something to do. Starts at
    /// 0 with every game.
    /// </summary>
    public int PhaseCount(Type phase)
    {
        lock (phaseCounts)
            return phaseCounts.GetValueOrDefault(phase);
    }

    public bool HasActiveContent
        => Phase != null && (Votings.Count > 0 || Sequences.Count > 0);

    public ConcurrentDictionary<UserId, GameUserEntry> Users { get; }

    public ConcurrentDictionary<string, int> RoleConfiguration { get; }

    private bool leaderIsPlayer;
    public bool LeaderIsPlayer
    {
        get => leaderIsPlayer;
        set
        {
            if (leaderIsPlayer == value)
                return;
            if (!value && Users.TryGetValue(Leader, out GameUserEntry? leader))
                leader.Character = null;
            leaderIsPlayer = value;
            SendEvent(new Events.SeatsChanged());
        }
    }

    private readonly Lock seatsLock = new();
    private readonly List<UserId> seats = [];
    private List<UserId> frozenSeats = [];
    private bool seatsFrozen;

    /// <summary>
    /// The seating order of the players, a circle: the left neighbour of a player is the entry
    /// before them, the left neighbour of the first is the last. In the lobby it is the order of
    /// all users who play (the leader who doesn't play has no seat); while a game runs it is the
    /// order frozen at its start (seat number = index + 1), which also keeps the players who
    /// left. A guest who joined while the game runs has no seat in it; they get one at the end
    /// of the lobby order. A snapshot, safe to enumerate from any thread.
    /// </summary>
    public IReadOnlyList<UserId> Seats
    {
        get
        {
            lock (seatsLock)
                return seatsFrozen ? [.. frozenSeats] : [.. seats.Where(HasSeat)];
        }
    }

    /// <summary>
    /// The user ids of the players of the last started game in the order of their seats (seat
    /// number = index + 1). They don't change until the next game starts.
    /// </summary>
    public IReadOnlyList<UserId> GameSeats
    {
        get
        {
            lock (seatsLock)
                return [.. frozenSeats];
        }
    }

    /// <summary>
    /// The seat number (1…n) of the user in the last started game, or <c>null</c> if the user
    /// didn't play it: the leader who doesn't play, or a guest who joined while it ran.
    /// </summary>
    public int? SeatOf(UserId user)
    {
        lock (seatsLock)
        {
            var index = frozenSeats.IndexOf(user);
            return index < 0 ? null : index + 1;
        }
    }

    private bool HasSeat(UserId user)
        => Users.ContainsKey(user) && (user != Leader || LeaderIsPlayer);

    /// <summary>
    /// Moves <paramref name="user"/> in front of <paramref name="before"/> (<c>null</c> = to the
    /// end), the others move up or down. Only in the lobby. The leader may move every player,
    /// a player only themself.
    /// </summary>
    public MoveSeatResult MoveSeat(UserId actor, UserId user, UserId? before)
    {
        if (actor != Leader && actor != user)
            return MoveSeatResult.NotYourSeat;
        lock (seatsLock)
        {
            if (seatsFrozen || Phase is not null)
                return MoveSeatResult.NotInLobby;
            var shown = seats.Where(HasSeat).ToList();
            if (!shown.Contains(user))
                return MoveSeatResult.NoSeat;
            if (before is UserId target && !shown.Contains(target))
                return MoveSeatResult.TargetHasNoSeat;
            if (before == user)
                return MoveSeatResult.Moved;
            _ = seats.Remove(user);
            if (before is UserId next)
                seats.Insert(seats.IndexOf(next), user);
            else
                seats.Add(user);
        }
        SendEvent(new Events.SeatsChanged());
        return MoveSeatResult.Moved;
    }

    public bool DeadCanSeeAllRoles { get; set; }

    public bool AllCanSeeRoleOfDead { get; set; }

    public bool AutostartVotings { get; set; }

    public bool AutoFinishVotings { get; set; }

    public bool UseVotingTimeouts { get; set; }

    public bool AutoFinishRounds { get; set; }

    /// <summary>
    /// Whether the game runs its own timers: voting timeouts and the automatic continue of
    /// sequences after 5 seconds. Tests that drive the game step by step turn them off, so the
    /// game state changes only through the test. A voting still finishes as soon as the last
    /// missing vote arrives.
    /// </summary>
    public bool BackgroundTimers { get; set; } = true;

    private GameMode? theme;

    /// <summary>The game mode; setting it resets <see cref="ModeSettings"/> to its defaults.</summary>
    public GameMode? Theme
    {
        get => theme;
        set
        {
            theme = value;
            lock (modeSettingsLock)
                ModeSettings = value?.DefaultSettings() ?? [];
        }
    }

    private readonly Lock modeSettingsLock = new();

    /// <summary>
    /// The values of the settings of <see cref="Theme"/> (see <see cref="ModeSetting"/>). The lobby
    /// changes them before the start; the logic reads them with <c>setting(name)</c>. A change
    /// replaces the whole snapshot, so a reader never sees a half-changed set.
    /// </summary>
    public IReadOnlyDictionary<string, object?> ModeSettings { get; private set; } = new Dictionary<string, object?>();

    /// <summary>
    /// Changes the values of some settings (name → value, as <see cref="ModeSetting"/> describes
    /// them). The caller validates them (<see cref="GameMode.ValidateSettings"/>).
    /// </summary>
    public void SetModeSettings(IEnumerable<KeyValuePair<string, object?>> values)
    {
        lock (modeSettingsLock)
        {
            var next = new Dictionary<string, object?>(ModeSettings);
            foreach (var (name, value) in values)
                next[name] = value;
            ModeSettings = next;
        }
    }

    /// <summary>
    /// Checks the count of every configured role again (the logic of a role may check its count
    /// against a setting) and corrects the counts the logic doesn't accept. Returns whether a
    /// count changed.
    /// </summary>
    public bool CorrectRoleCounts()
    {
        if (Theme is null)
            return false;
        var changed = false;
        foreach (var (role, count) in RoleConfiguration.ToArray())
        {
            var corrected = count;
            if (!Theme.CheckRoleUsage(role, ref corrected, 0, out _) && corrected != count)
            {
                RoleConfiguration[role] = corrected;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// Clears the character settings whose player no longer plays (they left the room, or the
    /// leader stopped playing). Only in the lobby: a running game keeps the values it started
    /// with. Returns whether a value changed.
    /// </summary>
    public bool ClearInvalidCharacterSettings()
    {
        if (Theme is null || Phase is not null)
            return false;
        var invalid = Theme.GetSettings()
            .Where(x => x.Type == ModeSettingType.Character
                && ModeSettings.TryGetValue(x.Name, out var value)
                && value is not null
                && x.Validate(value, this) is not null)
            .Select(x => new KeyValuePair<string, object?>(x.Name, null))
            .ToList();
        if (invalid.Count == 0)
            return false;
        SetModeSettings(invalid);
        return true;
    }

    /// <summary>Changes the value of one setting (see <see cref="SetModeSettings"/>).</summary>
    public void SetModeSetting(string name, object? value)
        => SetModeSettings([new(name, value)]);

    /// <summary>
    /// The result of the last game that had a winner: the round it ended in, the users who won and
    /// the name of the win condition that ended it (<c>null</c> if the caller of
    /// <see cref="StopGameAsync"/> named none). A stopped game without a winner leaves it unset.
    /// </summary>
    public (uint round, ReadOnlyMemory<UserId> winner, string? win)? Winner { get; set; }

    /// <summary>
    /// The faction of each player when the last game with a winner ended (user id → faction
    /// name), saved with <see cref="Winner"/>. A copy: the characters dealt for the next game
    /// must not show here before it starts.
    /// </summary>
    public IReadOnlyDictionary<UserId, string> FinalFactions { get; private set; } = new Dictionary<UserId, string>();

    /// <summary>
    /// The roles of each player who changed their role in the last game with a winner (user id →
    /// role names in their order, see <see cref="GameUserEntry.RolePath"/>), saved with <see
    /// cref="Winner"/>. Players who kept their dealt role aren't in it.
    /// </summary>
    public IReadOnlyDictionary<UserId, string[]> FinalRolePaths { get; private set; } = new Dictionary<UserId, string[]>();

    /// <summary>
    /// The cards of the deal that nobody got, neither as role nor as spare card. The deal sets
    /// them before the start, the start keeps them for the end screen.
    /// </summary>
    public IReadOnlyList<Type> UnusedCards { get; set; } = [];

    private Dictionary<UserId, Type[]> gameSpares = [];
    private Type[] gameUnused = [];

    /// <summary>
    /// The spare cards each player was dealt in the last game with a winner (user id → role
    /// names), saved with <see cref="Winner"/>. Players without spare cards aren't in it.
    /// </summary>
    public IReadOnlyDictionary<UserId, string[]> FinalSpares { get; private set; } = new Dictionary<UserId, string[]>();

    /// <summary>
    /// The unused cards of the last game with a winner (role names, see <see
    /// cref="UnusedCards"/>), saved with <see cref="Winner"/>.
    /// </summary>
    public IReadOnlyList<string> FinalUnused { get; private set; } = [];

    /// <summary>
    /// Deals the roles of <see cref="RoleConfiguration"/> to the players in their seat order,
    /// with the spare cards of the roles that have some (see <see cref="Deal"/>). Only in the
    /// lobby. Returns an error, or <c>null</c> when every player has a role.
    /// </summary>
    public string? DealRoles()
        => Phase is not null ? "game is already running" : Deal.Run(this);

    /// <summary>
    /// The number of cards the role configuration needs: one per player and the spare cards of
    /// every configured role with spares.
    /// </summary>
    public int CardCount
        => Users.Count + (LeaderIsPlayer ? 0 : -1)
            + RoleConfiguration.Sum(x => x.Value * Math.Max(0, Theme?.GetSpareCount(x.Key) ?? 0));

    public GameRoom(int id, UserInfo leader)
    {
        Id = id;
        Leader = leader.Id;
        Users = new ConcurrentDictionary<UserId, GameUserEntry>()
        {
            [leader.Id] = new GameUserEntry(leader),
        };
        seats.Add(leader.Id);
        RoleConfiguration = new ConcurrentDictionary<string, int>();
        ChatRooms = new Chats.ChatRooms(this);
    }

    public bool AddParticipant(UserInfo user)
    {
        if (Leader == user.Id || Users.ContainsKey(user.Id))
            return false;

        lock (seatsLock)
        {
            if (!Users.TryAdd(user.Id, new GameUserEntry(user)))
                return false;
            seats.Add(user.Id);
        }
        SendEvent(new Events.AddParticipant(user));
        SendEvent(new Events.SeatsChanged());
        return true;
    }

    public bool RemoveParticipant(UserInfo user)
    {
        if (Users.Count > 1 && user.Id == Leader)
            return false;
        lock (seatsLock)
        {
            _ = Users.Remove(user.Id, out _);
            _ = seats.Remove(user.Id);
        }
        _ = ClearInvalidCharacterSettings();
        SendEvent(new Events.RemoveParticipant(user.Id));
        SendEvent(new Events.SeatsChanged());
        return true;
    }

    public IEnumerable<Character> AllCharacters
        => Users.Values
            .Where(x => x.Character is not null)
            .Select(x => x.Character!);

    /// <summary>
    /// Any existing roles that are consideres as alive. All close to death roles are excluded.
    /// </summary>
    public IEnumerable<Character> EnabledCharacters
        => AllCharacters.Where(x => x.Enabled);

    /// <summary>The players with a role, enabled or not.</summary>
    public IEnumerable<Player> AllPlayers
        => Users.Values
            .Where(x => x.Character is not null)
            .Select(x => x.Player);

    /// <summary>The players with a role who are enabled.</summary>
    public IEnumerable<Player> EnabledPlayers
        => AllPlayers.Where(x => x.Enabled);

    public Character? TryGetRole(UserId id)
    {
        return Users.TryGetValue(id, out GameUserEntry? entry) ? entry.Character : null;
    }

    /// <summary>The player of a user; <c>null</c> for a user without a role.</summary>
    public Player? TryGetPlayer(UserId id)
        => Users.TryGetValue(id, out GameUserEntry? entry) && entry.Character is not null ? entry.Player : null;

    /// <summary>The user of a role instance, while the instance is the role of its player.</summary>
    public UserId? TryGetId(Character role)
        => role.Player is { } player && Users.TryGetValue(player.Id, out var entry) && entry.Character == role
            ? player.Id
            : null;

    /// <summary>The user of a player, while the player is in this room.</summary>
    public UserId? TryGetId(Player player)
        => Users.TryGetValue(player.Id, out var entry) && entry.Player == player ? player.Id : null;

    /// <summary>
    /// Gives the player the role <paramref name="role"/> (<c>change_role</c> in the logic). The new
    /// role instance is prepared where nobody sees it: it takes the player's state (enabled, hidden
    /// role) and the labels that aren't role bound (no attach hooks), starts with the default
    /// faction of the role and runs its <c>func create</c>. While it runs, the player's handle reads
    /// the new role: <c>@this</c> and every other way to the player reach the new role. Then one
    /// assignment makes it the player's role; if <c>func create</c> throws, the player keeps the
    /// old role. The old instance keeps its state. Everyone gets what they now see of the player, the player what they now see of the
    /// others, their chat rooms and the open votings. The same role again changes nothing.
    /// </summary>
    /// <exception cref="InvalidOperationException">The mode has no such role, or the
    /// <c>func create</c> of a new role of the player changes their role again.</exception>
    public void ChangeRole(Player player, Type role)
    {
        if (!Users.TryGetValue(player.Id, out var entry) || entry.Character is not Character old
            || old.GetType() == role)
            return;
        if (entry.Player.IsPreparing)
            throw new InvalidOperationException(
                $"The role of the player {player.Id} changes while a new role of them is prepared.");
        if (Theme?.GetCharacterName(role) is not string name || Theme.CreateCharacter(name) is not Character fresh)
            throw new InvalidOperationException($"The mode has no role {role.Name}.");

        var viewedBefore = Votings
            .Where(x => !x.Finished)
            .Select(x => (voting: x, visible: Voting.CanViewVoting(this, entry.User, old, x)))
            .ToList();

        fresh.PrepareFrom(old, entry.Player);
        entry.Player.Prepare(fresh);
        try
        {
            fresh.Init(this);
        }
        finally
        {
            entry.Player.Release();
        }
        entry.Character = fresh;
        fresh.EndPrepare();
        entry.AddToRolePath(role);

        SendEvent(new Events.OnRoleInfoChanged(entry.Player));
        foreach (var other in AllPlayers)
            if (other != entry.Player)
                SendEvent(new Events.OnRoleInfoChanged(other, target: entry.User.Id));
        SendEvent(new Events.SendChatRooms());
        foreach (var (voting, visible) in viewedBefore)
        {
            if (Voting.CanViewVoting(this, entry.User, fresh, voting))
                SendEvent(new Events.AddVoting(voting, entry.User.Id));
            else if (visible)
                SendEvent(new Events.RemoveVoting(voting.Id, entry.User.Id));
        }
    }

    /// <summary>
    /// Checks the invariants of the engine while a game runs: the current role of every player is
    /// the last entry of their role path. Only the tests call this, next to
    /// <see cref="GameMode.CheckInvariants"/>.
    /// </summary>
    public void CheckEngineInvariants(InvariantReport report)
    {
        if (Phase is null)
            return;
        foreach (var entry in Users.Values)
        {
            var path = entry.RolePath;
            if (entry.Character is not Character role || path.Count == 0)
                continue;
            report.Assert(this, path[^1] == role.GetType(), "RolePath", "engine",
                "The current role of a player is the last entry of their role path.",
                () => [new("player", entry.Player), new("role", role.GetType().Name),
                    new("path", string.Join(" → ", path.Select(x => x.Name)))]);
        }
    }

    /// <summary>
    /// Whether the user is the game master who doesn't play: they read and write every chat. A
    /// player who becomes leader during the game (the old one left) keeps their character and
    /// isn't this game master.
    /// </summary>
    public bool IsGameMasterWithoutCharacter(UserId user)
        => user == Leader && !LeaderIsPlayer && TryGetRole(user) is null;

    /// <summary>
    /// Whether the user can read a chat: the chat of the current scene (<paramref name="room"/>
    /// is <c>null</c>) or a chat room. The game master who doesn't play reads every chat, and
    /// everybody reads the chat of the lobby. Members read their room, alive or dead; a dead
    /// player who may see all roles reads every room. Guests read no chat during a game.
    /// </summary>
    public bool CanReadChat(UserId user, Chats.ChatId? room)
    {
        if (room is not Chats.ChatId id)
        {
            if (Phase?.CurrentScene is not Scene scene || IsGameMasterWithoutCharacter(user))
                return true;
            return TryGetRole(user) is Character role && scene.CanRead(this, role);
        }
        if (ChatRooms.Get(id) is not Chats.ChatRoom chat)
            return false;
        if (IsGameMasterWithoutCharacter(user))
            return true;
        if (TryGetRole(user) is not Character character)
            return false;
        return chat.Members.Contains(character) || (DeadCanSeeAllRoles && !character.Enabled);
    }

    /// <summary>
    /// Whether the user can write into a chat: the chat of the current scene
    /// (<paramref name="room"/> is <c>null</c>) or a chat room. The game master who doesn't play
    /// writes into every chat, and everybody writes into the chat of the lobby. Members write
    /// into their room, alive or dead. Guests write into no chat during a game.
    /// </summary>
    public bool CanWriteChat(UserId user, Chats.ChatId? room)
    {
        if (room is not Chats.ChatId id)
        {
            if (Phase?.CurrentScene is not Scene scene || IsGameMasterWithoutCharacter(user))
                return true;
            return TryGetRole(user) is Character role && scene.CanWrite(this, role);
        }
        if (ChatRooms.Get(id) is not Chats.ChatRoom chat)
            return false;
        if (IsGameMasterWithoutCharacter(user))
            return true;
        return TryGetRole(user) is Character character && chat.Members.Contains(character);
    }

    /// <summary>
    /// Whether a chat message of the user is accepted. The user must be able to write into the
    /// chat (<see cref="CanWriteChat"/>). A message to the chat of the scene must also be written
    /// in the current scene (<paramref name="phase"/>), unless it comes from the game master who
    /// doesn't play.
    /// </summary>
    public bool AcceptsChatMessage(UserId user, string? phase, Chats.ChatId? room)
        => CanWriteChat(user, room) && (
            room is not null
            || Phase?.CurrentScene is not Scene scene
            || scene.LanguageId == phase
            || IsGameMasterWithoutCharacter(user)
        );

    /// <summary>The role configuration has as many cards as the deal needs (<see cref="CardCount"/>).</summary>
    public bool FullConfiguration => RoleConfiguration.Values.Sum() == CardCount;

    /// <summary>
    /// Whether nobody can win yet: a game of a mode that locks its wins (<see
    /// cref="GameMode.LocksWin"/>) starts locked until the logic calls <c>unlock_win()</c>.
    /// </summary>
    public bool WinLocked { get; set; }

    private int lockNextPhase;
    public void NextScene()
    {
        if (Interlocked.Exchange(ref lockNextPhase, 1) != 0)
            return;
        try
        {
            var cycleBreaker = new HashSet<Type>();
            while (Phase != null)
            {
            loadNextScene:
                // the rooms of the scene that is left end with it, before the next scene starts
                if (Phase.CurrentScene is Scene left)
                    ChatRooms.RemovePinnedTo(left);
                if (Phase.NextScene(this))
                {
                    // The scene start may have killed someone: disable them now (auto steps),
                    // so neither the win check nor the next votings see them alive.
                    RunAutoSteps();
                    // check win condition
                    if (TryFinishGame())
                        return;
                    // start scene related stuff and finalize
                    if (!AutoFinishRounds || HasActiveContent)
                    {
                        Serilog.Log.Verbose("Core: Enter next scene");
                        SendEvent(new Events.NextPhase(Phase.CurrentScene));
                        // who reads and writes the chat of the scene may have changed
                        SendEvent(new Events.SendChatRooms());
                        foreach (var @event in Events)
                        {
                            AddSequence(@event.TargetPhase(Phase));
                            if (Phase.CurrentScene is not null)
                                AddSequence(@event.TargetScene(Phase.CurrentScene));
                        }
                        _ = Events.RemoveAll(x => x.Finished(this));
                        return;
                    }
                    // If there is no active content and the auto finish rounds is enabled, we can
                    // just skip to the next scene. This can be repeated indefinetely until we have
                    // an active scene or the phase has no more scenes to run.
                    Serilog.Log.Verbose("Core: Skip scene {name} without active content", Phase.CurrentScene?.LanguageId);
                    goto loadNextScene;
                }
                Phase = Phase.Next(this);
                Serilog.Log.Verbose("Core: Continue to phase {name}", Phase?.LanguageId);
                if (Phase is null || !cycleBreaker.Add(Phase.GetType()))
                {
                    Phase = null;
                    _ = StopGameAsync(null);
                    return;
                }
            }
        }
        finally
        {
            _ = Interlocked.Exchange(ref lockNextPhase, 0);
        }
    }

    public async Task StartGameAsync()
    {
        Winner = null;
        FinalFactions = new Dictionary<UserId, string>();
        FinalRolePaths = new Dictionary<UserId, string[]>();
        ExecutionRound++;
        lock (sequencesLock)
            sequences.Clear();
        ChatRooms.Clear();
        lock (phaseCounts)
            phaseCounts.Clear();
        // the players keep their seats for the whole game
        lock (seatsLock)
        {
            frozenSeats = [.. seats.Where(x => Users.TryGetValue(x, out var entry) && entry.Character is not null)];
            seatsFrozen = true;
        }
        foreach (var entry in Users.Values)
            entry.StartRolePath();
        FinalSpares = new Dictionary<UserId, string[]>();
        FinalUnused = [];
        gameSpares = Users
            .Where(x => x.Value.Character is { Spares.Count: > 0 })
            .ToDictionary(x => x.Key, x => x.Value.Character!.Spares.ToArray());
        gameUnused = [.. UnusedCards];
        UnusedCards = [];
        SendEvent(new Events.GameStart());
        SendEvent(new Events.SeatsChanged());
        // initialize all Character
        // a func create may change the role of another player: their replaced role isn't created
        foreach (var character in EnabledCharacters.ToList())
            if (TryGetId(character) is not null)
                character.Init(this);
        // Setup phases
        WinLocked = Theme?.LocksWin ?? false;
        Phase = Theme?.GetStartPhase(this);
        NextScene();
        // update user cache. Guests exist only in memory: a reload finds nothing for them (this
        // threw an InvalidCastException after the game had already started) and needs MongoDB.
        foreach (var (id, entry) in Users)
            if (!entry.User.IsGuest && Theme is not null
                && await Theme.Users.GetUser(id, false) is UserInfo user)
                entry.User = user;
        // post init
        Theme?.PostInit(this);

    }

    /// <summary>
    /// Ends the game. <paramref name="winner"/> are the winners (<c>null</c> if nobody won), and
    /// <paramref name="win"/> is the name of the win condition that ended the game.
    /// </summary>
    public async Task StopGameAsync(ReadOnlyMemory<Player>? winner, string? win = null)
    {
        ExecutionRound++;
        // a game can end while a scene has open votings: nobody may vote in them, also not while
        // the stats are saved below
        ClearVotings();

        if (winner != null)
        {
            var winnerSpan = winner.Value;
            var winIds = new List<UserId>(winner.Value.Length);
            var xpMultiplier = AllCharacters.Count() * 0.15 - 0.15;
            try
            {
                await Task.WhenAll(Users.Select(
                    arg => UpdateScoreboard(arg.Key, arg.Value, winnerSpan, winIds, xpMultiplier)
                ));
            }
            catch (Exception e)
            {
                Serilog.Log.Error(e, "cannot calculate winner stats");
            }
            FinalFactions = Users
                .Where(x => x.Value.Character?.Faction is not null)
                .ToDictionary(x => x.Key, x => x.Value.Character!.Faction!.Name);
            FinalRolePaths = Users
                .Select(x => (id: x.Key, path: x.Value.RolePath))
                .Where(x => x.path.Count > 1)
                .ToDictionary(x => x.id, x => x.path.Select(x => Theme?.GetCharacterName(x) ?? x.Name).ToArray());
            FinalSpares = gameSpares.ToDictionary(x => x.Key, x => x.Value.Select(x => Theme?.GetCharacterName(x) ?? x.Name).ToArray());
            FinalUnused = [.. gameUnused.Select(x => Theme?.GetCharacterName(x) ?? x.Name)];
            // the winner last: the game data of another thread reads the result once it has a winner
            Winner = (ExecutionRound, winIds.ToArray(), win);
        }
        Phase = null;
        lock (seatsLock)
            seatsFrozen = false;
        ChatRooms.Clear();
        SendEvent(new Events.GameEnd());
        SendEvent(new Events.SeatsChanged());
        SendEvent(new Events.SendChatRooms());
        if (winner != null)
            SendEvent(new Events.SendStats());
        foreach (var player in AllPlayers)
            SendEvent(new Events.OnRoleInfoChanged(player, ExecutionRound));
    }

    private Task UpdateScoreboard(UserId id, GameUserEntry entry, ReadOnlyMemory<Player> winnerSpan, List<UserId> winIds, double xpMultiplier)
    {
        uint dLeader = 0, dKilled = 0, dWinGames = 0, dLooseGames = 0;
        ulong dXP = 0;
        if (id == Leader && !LeaderIsPlayer)
        {
            dLeader++;
            dXP += (ulong)Math.Round(xpMultiplier * 100);
        }
        if (entry.Character != null)
        {
            if (entry.Character.Enabled)
            {
                dXP += (ulong)Math.Round(xpMultiplier * 160);
            }
            else
            {
                dKilled++;
            }

            bool won = false;
            foreach (var other in winnerSpan.Span)
                if (other == entry.Player)
                {
                    won = true;
                    break;
                }
            if (won)
            {
                dWinGames++;
                dXP += (ulong)Math.Round(xpMultiplier * 120);
                winIds.Add(id);
            }
            else
            {
                dLooseGames++;
            }
        }
        return entry.User.Stats.IncAsync(dWinGames, dKilled, dLooseGames, dLeader, dXP);
    }


    public event EventHandler<GameEvent>? OnEvent;

    public void SendEvent<T>(T @event)
        where T : GameEvent
    {
        OnEvent?.Invoke(this, @event);
        if (@event.GetLogMessage() is Chats.ChatServiceMessage message)
            SendChat(message);
    }

    public void SendChat<T>(T message)
        where T : Chats.ChatServiceMessage
        => SendEvent(message);

    /// <summary>
    /// Continues the game: the next step of the active sequences, and after the last one the next
    /// scene. Open votings block it, unless <paramref name="force"/> is set.
    /// </summary>
    /// <param name="force">The leader moves the game on: the open votings are dropped without a
    /// result, and the game enters the next scene even if <see cref="AutoFinishRounds"/> is off.
    /// </param>
    public void Continue(bool force = false)
    {
        // check win condition
        if (TryFinishGame())
            return;
        // if we still have a voting, never skip to the next
        if (Phase is null || Votings.Count > 0)
        {
            if (!force)
                return;
            ClearVotings();
        }
        // check if we can continue active sequences
        while (true)
        {
            Sequence last;
            lock (sequencesLock)
            {
                if (sequences.Count == 0)
                    break;
                last = sequences[^1];
            }
            // run the game logic outside the lock, it can add new sequences
            last.Continue(this);
            if (!last.Active)
            {
                // Remove this sequence and not just the last element: the step above may have
                // added a new sequence on top of it.
                lock (sequencesLock)
                    _ = sequences.Remove(last);
            }
            else
            {
                SendEvent(new Events.SendSequences());
                AutoContinueSequence();
                return;
            }
        }
        AutoContinueSequence();
        SendEvent(new Events.SendSequences());
        // The sequences may have changed the game (auto steps disable killed characters), so
        // check again before entering the next scene.
        if (TryFinishGame())
            return;
        // continue to the next active scene; without auto finish rounds only the leader does
        if (AutoFinishRounds || force)
            NextScene();
    }

    /// <summary>
    /// Runs the auto steps at the top of the sequence stack, which don't have to wait for anyone,
    /// and removes the finished sequences. Stops at the first normal step.
    /// </summary>
    private void RunAutoSteps()
    {
        var removed = false;
        while (true)
        {
            Sequence? last;
            lock (sequencesLock)
                last = sequences.Count > 0 ? sequences[^1] : null;
            if (last is null)
                break;
            last.ContinueAutoSteps(this);
            if (last.Active)
                break;
            lock (sequencesLock)
                _ = sequences.Remove(last);
            removed = true;
        }
        if (removed)
            SendEvent(new Events.SendSequences());
    }

    /// <summary>
    /// Checks the win conditions and ends the game if one matches. Not while sequences are
    /// pending: the characters they belong to may be dying and stay enabled until their
    /// KillCharacter sequence ran, so they would be counted as alive (e.g. a dying Hunter as the
    /// last survivor). The check after the sequences are done decides then.
    /// </summary>
    private bool TryFinishGame()
    {
        if (Sequences.Count > 0 || WinLocked)
            return false;
        if (!new WinCondition().Check(this, out ReadOnlyMemory<Player>? winner, out var win))
            return false;
        _ = StopGameAsync(winner, win);
        return true;
    }

    /// <summary>
    /// Waits before the sequences continue automatically (see <see cref="BackgroundTimers"/>).
    /// Tests replace it to decide when the timers fire.
    /// </summary>
    public Func<TimeSpan, Task> AutoContinueDelay { get; set; } = Task.Delay;

    private int lastSequenceCounter;

    /// <summary>
    /// Continues the sequences after a delay. Every call restarts the wait: only the timer of the
    /// last call continues, the older ones do nothing.
    /// </summary>
    private void AutoContinueSequence()
    {
        if (!AutoFinishRounds || !BackgroundTimers)
            return;
        var expectedCounter = Interlocked.Increment(ref lastSequenceCounter);
        lock (sequencesLock)
            if (sequences.Count == 0)
                return;
        var gameStep = ExecutionRound;
        _ = Task.Run(async () =>
        {
            await AutoContinueDelay(TimeSpan.FromSeconds(5));
            if (Volatile.Read(ref lastSequenceCounter) != expectedCounter
                || gameStep != ExecutionRound)
                return;
            Continue(false);
        });
    }

    /// <summary>
    /// The sequence whose auto step is executed right now, otherwise <c>null</c>.
    /// </summary>
    internal Sequence? RunningAutoStep { get; set; }

    private void WarnIfInAutoStep(string what)
    {
        if (RunningAutoStep is not Sequence sequence)
            return;
        Serilog.Log.Warning(
            "Game logic error: auto step {step} of sequence {sequence} started {what}",
            sequence.Step, sequence.Name, what
        );
        SendEvent(new Events.ErrorMessage(
            $"Game logic error: an auto step of sequence {sequence.Name} started {what}."
        ));
    }

    public void AddSequence(Sequence? sequence)
    {
        if (sequence is null)
            return;
        WarnIfInAutoStep($"the sequence {sequence.Name}");
        lock (sequencesLock)
            sequences.Add(sequence);
        // Send after adding: the event used to be sent first and only contained the new sequence
        // if it happened to be serialized after the Add.
        SendEvent(new Events.SendSequences());
        AutoContinueSequence();
    }

    public void AddVoting(Voting voting)
    {
        WarnIfInAutoStep($"the voting {voting.LanguageId}");
        // A voting without options or voters can never get a result. It would finish at once
        // and could respawn itself until the stack overflows (S-RUN-12). This is a bug in the
        // game logic: skip the voting and tell everyone.
        var hasOptions = voting.Options.Any();
        var hasVoters = voting.GetVoter(this).Any();
        if (!hasOptions || !hasVoters)
        {
            Serilog.Log.Warning(
                "Game logic error: voting {voting} ignored, it has no {missing} (round {round})",
                voting.LanguageId,
                hasOptions ? "voters" : "options",
                ExecutionRound
            );
            SendEvent(new Events.ErrorMessage(
                $"Game logic error: voting {voting.LanguageId} was skipped because it has no " +
                (hasOptions ? "voters" : "options") + "."
            ));
            return;
        }
        Votings.Add(voting);
        voting.Started = AutostartVotings;
        if (UseVotingTimeouts)
            _ = voting.SetTimeout(this, true);
        SendEvent(new Events.AddVoting(voting));
    }

    public void RemoveVoting(Voting voting)
    {
        _ = Votings.Remove(voting);
        SendEvent(new Events.RemoveVoting(voting.Id));
    }

    public void ClearVotings()
    {
        foreach (var voting in Votings)
        {
            voting.Abort();
            SendEvent(new Events.RemoveVoting(voting.Id));
        }
        Votings.Clear();
    }

    public void AddEvent(Event @event)
    {
        AddSequence(@event.TargetNow);
        if (@event.Finished(this))
            return;
        Events.Add(@event);
    }

    public void AddRandomEvent()
    {
        if (Theme is null)
            return;
        var set = new HashSet<Type>();
        foreach (var type in Theme.GetEvents())
            _ = set.Add(type);
        while (set.Count > 0)
        {
            var type = set.ElementAt((int)Tools.GetRandom(set.Count));
            _ = set.Remove(type);
            var @event = Activator.CreateInstance(type) as Event;
            if (@event is not null && @event.Enable(this))
            {
                AddEvent(@event);
                return;
            }
        }
    }
}
