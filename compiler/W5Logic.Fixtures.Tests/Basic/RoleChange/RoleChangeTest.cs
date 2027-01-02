using System.Text.Json;
using Test.Logic.Basic.RoleChange.Mode;
using Test.Tools;
using Werewolf.Theme;
using Werewolf.Theme.Events;
using Werewolf.Theme.Labels;

namespace Test.Logic.Basic.RoleChange;

/// <summary>
/// <c>change_role</c>: the player keeps their state and every reference to them, the labels move
/// except the <c>role_bound</c> ones, the new role runs its <c>func create</c>, and the engine
/// records the role path.
/// </summary>
[TestClass]
public class RoleChangeTest
{
    /// <summary>Two users and the thief, in the scene Prepare.</summary>
    private static async Task<(Runner<Mode_Mode> Runner, GameRoom Game, Character[] Users, Character_Thief Thief)> Start()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(2).InitChars<Character_Thief>(1);
        var game = runner.GameRoom;
        game.AutoFinishRounds = false;
        await game.StartGameAsync();
        IsInstanceOfType<Scene_Prepare>(game.Phase?.CurrentScene);
        var users = Enumerable.Range(0, 2).Select(i => (Character)game.GetCharacter<Character_User>(i)).ToArray();
        return (runner, game, users, game.GetCharacter<Character_Thief>(0));
    }

    private static bool Has<TLabel>(Character character)
        where TLabel : class, ICharacterLabel
        => character.Labels.GetEffect<TLabel>() is not null;

    private static void NoEngineFailures(GameRoom game)
    {
        var report = new InvariantReport();
        game.CheckEngineInvariants(report);
        AreEqual(0, report.Failures.Count, string.Join("\n", report.Failures));
    }

    [TestMethod]
    public async Task TheBuiltInGivesTheNewRoleAndMovesTheLabels()
    {
        var (_, game, _, thief) = await Start();
        var player = thief.Player!;
        game.NextScene();
        IsInstanceOfType<Scene_Steal>(game.Phase?.CurrentScene);

        var wolf = IsInstanceOfType<Character_Wolf>(player.Character);
        AreSame(player, wolf.Player);
        AreEqual(Faction_Wolves.Instance, wolf.Faction);
        IsTrue(wolf.Enabled);
        // the labels move, and their references reach the player
        IsTrue(Has<Label_Carried>(wolf));
        AreEqual(player, wolf.Labels.GetEffect<Label_Follows>()!.Member_who);
        // a role-bound label stays with the old role
        IsFalse(Has<Label_Tool>(wolf));
        IsTrue(Has<Label_Tool>(thief));
        // func create ran on the new role, with `@this` as the player
        IsTrue(Has<Label_Fangs>(wolf));
        IsFalse(Has<Label_Fangs>(thief));
        AreEqual(player, wolf.Labels.GetEffect<Label_Born>()!.Member_who);
        // there the player is the wolf in every way
        IsTrue(Has<Label_Pack>(wolf));
        IsFalse(Has<Label_Pack>(thief));
        // the old instance belongs to nobody
        IsNull(game.TryGetId(thief));
        AreEqual(game.TryGetId(player), game.TryGetId(wolf));

        var entry = game.Users[player.Id];
        CollectionAssert.AreEqual(new[] { typeof(Character_Thief), typeof(Character_Wolf) }, entry.RolePath.ToArray());
        NoEngineFailures(game);
    }

    [TestMethod]
    public async Task TheViewOfTheNewRoleDecides()
    {
        var (_, game, users, thief) = await Start();
        var player = thief.Player!;
        // the first user was shown the thief
        AreEqual(typeof(Character_Thief), player.Character.GetSeenRole(game, users[0]));
        AreEqual(typeof(Character_Masked), player.Character.GetSeenRole(game, users[1]));

        game.ChangeRole(player, typeof(Character_Wolf));
        AreEqual(typeof(Character_Masked), player.Character.GetSeenRole(game, users[0]));
        AreEqual(typeof(Character_Masked), player.Character.GetSeenRole(game, users[1]));

        // another wolf sees the wolf
        var other = users[1].Player!;
        game.ChangeRole(other, typeof(Character_Wolf));
        AreEqual(typeof(Character_Wolf), player.Character.GetSeenRole(game, other.Character));
        AreEqual(typeof(Character_Masked), player.Character.GetSeenRole(game, users[0]));
    }

    [TestMethod]
    public async Task ChatsVotingsAndSequencesReachTheNewRole()
    {
        var (runner, game, users, thief) = await Start();
        var player = thief.Player!;
        var den = game.ChatRooms.Find("den").Single();
        var pick = game.ExpectVoting<Voting_Pick>();
        var thiefTalk = game.ExpectVoting<Voting_ThiefTalk>();
        var wolfTalk = game.ExpectVoting<Voting_WolfTalk>();
        var watch = game.Sequences.OfType<Sequence_Watch>().Single();
        IsTrue(Voting.CanViewVoting(game, game.Users[player.Id].User, thief, thiefTalk));
        IsFalse(Voting.CanViewVoting(game, game.Users[player.Id].User, thief, wolfTalk));
        // a vote of the thief stays
        IsNull(thiefTalk.Vote(game, thief, users[1]));
        runner.ClearEvents();
        var otherUser = game.Users[game.TryGetId(users[0])!.Value].User;

        game.ChangeRole(player, typeof(Character_Wolf));
        var wolf = player.Character;

        // the chat room
        IsTrue(game.ChatRooms.Get(den)!.Members.Contains(player));
        IsTrue(runner.HasCapturedEvents<SendChatRooms>());
        // the voting for the player: the wolf votes, and the choice names the player
        IsNull(pick.Vote(game, wolf, users[0]));
        pick.FinishVoting(game);
        AreEqual(player, users[0].Labels.GetEffect<Label_PickedBy>()!.Member_by);
        // the player sees the votings of the new role only, and only they are told
        var id = player.Id;
        IsTrue(runner.HasCapturedEvents<AddVoting>(x => x.Voting == wolfTalk && x.Target == id));
        IsTrue(runner.HasCapturedEvents<RemoveVoting>(x => x.Id == thiefTalk.Id && x.Target == id));
        // a voting that stays visible is sent again (what the player may do changed), never removed
        IsTrue(runner.HasCapturedEvents<AddVoting>(x => x.Voting == pick && x.Target == id));
        IsFalse(runner.HasCapturedEvents<RemoveVoting>(x => x.Id == pick.Id && x.Target == id));
        IsFalse(runner.HasCapturedEvents<AddVoting>(x => x.Target != id));
        IsFalse(runner.HasCapturedEvents<AddVoting>(x => x.CanSendTo(game, otherUser)));
        IsFalse(runner.HasCapturedEvents<RemoveVoting>(x => x.Target == id && x.CanSendTo(game, otherUser)));
        IsTrue(thiefTalk.Options.Any(x => x.option.Users.Contains(id)));
        IsTrue(wolfTalk.CanVote(game, wolf));
        // the role card for everyone, the others for the player
        IsTrue(runner.HasCapturedEvents<OnRoleInfoChanged>(x => x.Target is null));
        IsTrue(runner.HasCapturedEvents<OnRoleInfoChanged>(x => x.Target == id));
        // the sequence
        watch.Continue(game);
        watch.Continue(game);
        IsTrue(Has<Label_WatchedWolf>(wolf));
        IsFalse(Has<Label_WatchedWolf>(thief));
    }

    [TestMethod]
    public async Task TheRoleChangesBackAndForth()
    {
        var (_, game, _, thief) = await Start();
        var player = thief.Player!;
        var entry = game.Users[player.Id];

        game.ChangeRole(player, typeof(Character_Wolf));
        var firstWolf = player.Character;
        game.ChangeRole(player, typeof(Character_Thief));
        var secondThief = IsInstanceOfType<Character_Thief>(player.Character);
        NoEngineFailures(game);
        game.ChangeRole(player, typeof(Character_Wolf));
        var secondWolf = IsInstanceOfType<Character_Wolf>(player.Character);
        // the same role again changes nothing
        game.ChangeRole(player, typeof(Character_Wolf));
        AreSame(secondWolf, player.Character);

        CollectionAssert.AreEqual(
            new[] { typeof(Character_Thief), typeof(Character_Wolf), typeof(Character_Thief), typeof(Character_Wolf) },
            entry.RolePath.ToArray());
        NoEngineFailures(game);
        // the role-bound labels stay with the instance that had them
        IsTrue(Has<Label_Tool>(thief));
        IsFalse(Has<Label_Tool>(secondThief));
        IsTrue(Has<Label_Fangs>(firstWolf));
        IsFalse(Has<Label_Fangs>(secondThief));
        // every wolf gets new fangs; the others keep moving
        IsTrue(Has<Label_Fangs>(secondWolf));
        IsTrue(Has<Label_Carried>(secondWolf));
        AreEqual(Faction_Village.Instance, secondThief.Faction);
        AreEqual(Faction_Wolves.Instance, secondWolf.Faction);
    }

    [TestMethod]
    public async Task ADisabledPlayerStaysDisabled()
    {
        var (_, game, _, thief) = await Start();
        var player = thief.Player!;
        thief.Enabled = false;
        game.ChangeRole(player, typeof(Character_Wolf));
        IsFalse(player.Enabled);
        IsFalse(player.Character.Enabled);
    }

    [TestMethod]
    public async Task TheEndOfTheGameNamesTheRolePaths()
    {
        var (_, game, users, thief) = await Start();
        var player = thief.Player!;
        game.ChangeRole(player, typeof(Character_Wolf));
        await game.StopGameAsync(new Player[] { player });

        var userId = game.TryGetId(users[0])!.Value;
        string[] expected = ["Thief", "Wolf"];
        CollectionAssert.AreEqual(expected, game.FinalRolePaths[player.Id]);
        IsFalse(game.FinalRolePaths.ContainsKey(userId));

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            new GameEnd().WriteContent(writer, game, game.Users[userId].User);
            writer.WriteEndObject();
        }
        using var json = JsonDocument.Parse(stream.ToArray());
        var paths = json.RootElement.GetProperty("role-paths");
        AreEqual("Thief,Wolf", string.Join(",", paths.GetProperty(player.Id.ToString()).EnumerateArray().Select(x => x.GetString())));
        IsFalse(paths.TryGetProperty(userId.ToString(), out _));
    }

    [TestMethod]
    public async Task AHiddenRoleStaysHidden()
    {
        var (_, game, _, thief) = await Start();
        var player = thief.Player!;
        thief.RoleHidden = true;
        game.ChangeRole(player, typeof(Character_Wolf));
        IsTrue(player.Character.RoleHidden);
    }

    [TestMethod]
    public async Task AFailedCreateKeepsTheOldRole()
    {
        var (_, game, _, thief) = await Start();
        var player = thief.Player!;
        // the create of Broken spawns a voting whose create changes the role again
        _ = ThrowsExactly<InvalidOperationException>(() => game.ChangeRole(player, typeof(Character_Broken)));
        AreSame(thief, player.Character);
        AreEqual(player.Id, game.TryGetId(thief));
        CollectionAssert.AreEqual(new[] { typeof(Character_Thief) }, game.Users[player.Id].RolePath.ToArray());
        // the handle reads the current role again, and a later change works
        game.ChangeRole(player, typeof(Character_Wolf));
        IsInstanceOfType<Character_Wolf>(player.Character);
        NoEngineFailures(game);
    }

    [TestMethod]
    public async Task ARoleOutsideTheModeIsAnError()
    {
        var (_, game, _, thief) = await Start();
        var player = thief.Player!;
        _ = ThrowsExactly<InvalidOperationException>(() => game.ChangeRole(player, typeof(Character_Masked)));
        AreSame(thief, player.Character);
    }

    [TestMethod]
    public async Task WithoutResultTheRolePathsAreEmpty()
    {
        var (_, game, _, thief) = await Start();
        game.ChangeRole(thief.Player!, typeof(Character_Wolf));
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            GameEnd.WriteResult(writer, game, null);
            writer.WriteEndObject();
        }
        StringAssert.Contains(System.Text.Encoding.UTF8.GetString(stream.ToArray()), "\"role-paths\":{}");
    }
}
