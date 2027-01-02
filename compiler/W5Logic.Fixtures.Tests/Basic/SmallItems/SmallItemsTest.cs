using Test.Logic.Basic.SmallItems.Mode;
using Test.Tools;
using Test.Tools.Scenarios;
using Werewolf.Theme;

namespace Test.Logic.Basic.SmallItems;

/// <summary>
/// The small language items: <c>hide_role</c>/<c>show_role</c>/<c>role_hidden</c>, the voters of
/// a voting (<c>voters disabled;</c>, <c>voters all;</c>, inherited), <c>phase_count</c> and the
/// weight of a vote (<c>func weight</c>).
/// </summary>
[TestClass]
public class SmallItemsTest
{
    /// <summary>Three users and the boss, in the scene Vote of the first day.</summary>
    private static async Task<(GameRoom Game, Character[] Users, Character Boss)> Start(bool allSeeRoleOfDead = false)
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(3).InitChars<Character_Boss>(1);
        var game = runner.GameRoom;
        game.AllCanSeeRoleOfDead = allSeeRoleOfDead;
        game.DeadCanSeeAllRoles = false;
        await game.StartGameAsync();
        IsInstanceOfType<Scene_Vote>(game.Phase?.CurrentScene);
        var users = Enumerable.Range(0, 3).Select(i => (Character)game.GetCharacter<Character_User>(i)).ToArray();
        return (game, users, game.GetCharacter<Character_Boss>(0));
    }

    private static (long Days, long Nights) Counted(GameRoom game)
    {
        var label = game.Labels.GetEffects<Label_Counted>().Single();
        return (label.Member_days, label.Member_nights);
    }

    private static string Json(Action<System.Text.Json.Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new System.Text.Json.Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            write(writer);
            writer.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void DoesNotContain(string value, string part)
        => IsFalse(value.Contains(part, StringComparison.Ordinal), value);

    private static void Next(GameRoom game)
    {
        game.ClearVotings();
        game.NextScene();
    }

    [TestMethod]
    public async Task PhaseCountCountsEveryStartOfThePhase()
    {
        var (game, _, _) = await Start();
        AreEqual((1L, 0L), Counted(game));
        Next(game);
        IsInstanceOfType<Scene_Sleep>(game.Phase?.CurrentScene);
        AreEqual((1L, 1L), Counted(game));
        Next(game);
        IsInstanceOfType<Scene_Vote>(game.Phase?.CurrentScene);
        AreEqual((2L, 1L), Counted(game));
        // a new game counts again from the start
        await game.StopGameAsync(null);
        await game.StartGameAsync();
        AreEqual((1L, 0L), Counted(game));
    }

    [TestMethod]
    public async Task TheWeightBreaksATie()
    {
        var (game, users, boss) = await Start();
        var voting = game.ExpectVoting<Voting_Pick>();
        IsNull(voting.Vote(game, boss, users[0]));
        IsNull(voting.Vote(game, users[1], users[2]));
        var bossId = game.TryGetId(boss)!.Value;
        var userId = game.TryGetId(users[1])!.Value;
        int OptionOf(Werewolf.User.UserId voter) => voting.Options.Single(x => x.option.Users.Contains(voter)).id;
        AreEqual(2L, voting.WeightOf(game, bossId));
        // the weight travels with the vote and with the voting
        StringAssert.Contains(Json(w => new Werewolf.Theme.Events.SetVotingVote(voting, OptionOf(bossId), bossId).WriteContent(w, game, game.Users[bossId].User)),
            $"\"weights\":{{\"{bossId}\":2}}");
        StringAssert.Contains(Json(w => { w.WritePropertyName("v"); voting.WriteToJson(w, game, game.Users[bossId].User); }),
            $"\"weights\":{{\"{bossId}\":2}}");
        DoesNotContain(Json(w => new Werewolf.Theme.Events.SetVotingVote(voting, OptionOf(userId), userId).WriteContent(w, game, game.Users[bossId].User)),
            "weights");
        // a vote for an option sends the weights of everyone who voted for it
        StringAssert.Contains(Json(w => new Werewolf.Theme.Events.SetVotingVote(voting, OptionOf(bossId), userId).WriteContent(w, game, game.Users[bossId].User)),
            $"\"weights\":{{\"{bossId}\":2}}");
        voting.FinishVoting(game);
        users[0].ExpectLabel<Werewolf.Theme.Labels.ICharacterLabel, Label_Picked>();
        users[2].ExpectNoLabel<Werewolf.Theme.Labels.ICharacterLabel, Label_Picked>();
    }

    [TestMethod]
    public async Task AVoteWithoutWeightDoesNotCount()
    {
        var (game, users, _) = await Start();
        _ = Werewolf.Theme.Tools.Add(game, users[1], new Label_Muted());
        var voting = game.ExpectVoting<Voting_Pick>();
        IsNull(voting.Vote(game, users[1], users[2]));
        var mutedId = game.TryGetId(users[1])!.Value;
        AreEqual(0L, voting.WeightOf(game, mutedId));
        StringAssert.Contains(Json(w => { w.WritePropertyName("v"); voting.WriteToJson(w, game, game.Users[mutedId].User); }),
            $"\"weights\":{{\"{mutedId}\":0}}");
        voting.FinishVoting(game);
        // the only vote weighs 0: as if nobody voted
        foreach (var user in users)
            user.ExpectNoLabel<Werewolf.Theme.Labels.ICharacterLabel, Label_Picked>();
    }

    [TestMethod]
    public async Task OnlyDisabledPlayersVoteInAVotingForThem()
    {
        var (game, users, boss) = await Start();
        // nobody is disabled: the scene didn't spawn it
        IsFalse(game.Votings.OfType<Voting_Ghosts>().Any());
        var ghosts = new Voting_Ghosts(game);
        IsFalse(ghosts.CanVote(game, users[0]));
        users[0].Enabled = false;
        IsTrue(ghosts.CanVote(game, users[0]));
        IsFalse(ghosts.CanVote(game, boss));
        CollectionAssert.AreEqual(new[] { users[0] }, ghosts.GetVoter(game).Select(x => x.Character).ToArray());
        // the default: only enabled players
        IsFalse(game.ExpectVoting<Voting_Pick>().CanVote(game, users[0]));
        // inherited from the base, and everybody
        var inherited = new Voting_AllGhosts(game);
        AreEqual(VoterScope.Disabled, inherited.Voters);
        var all = new Voting_Everybody(game);
        IsTrue(all.CanVote(game, users[0]));
        IsTrue(all.CanVote(game, boss));
    }

    [TestMethod]
    public async Task TheVoterInvariantAcceptsAVoteOnlyInTheVoterScope()
    {
        var (game, users, _) = await Start();
        static List<string> Check(GameRoom game)
        {
            var report = new InvariantReport();
            game.Theme!.CheckInvariants(game, report);
            return [.. report.Failures.Select(x => x.ToString())];
        }
        // a vote in a voting for the enabled players, then the voter is disabled
        var pick = game.ExpectVoting<Voting_Pick>();
        IsNull(pick.Vote(game, users[1], users[2]));
        users[1].Enabled = false;
        var failures = Check(game);
        AreEqual(1, failures.Count, string.Join("\n", failures));
        StringAssert.Contains(failures[0], "VoterScope");
        pick.FinishVoting(game);
        // a disabled player votes in a voting for the disabled
        var ghosts = new Voting_Ghosts(game);
        game.AddVoting(ghosts);
        IsNull(ghosts.Vote(game, game.TryGetId(users[1])!.Value, ghosts.Options.First().id));
        failures = Check(game);
        AreEqual(0, failures.Count, string.Join("\n", failures));
        // the player is enabled again: the vote for the disabled no longer fits
        users[1].Enabled = true;
        failures = Check(game);
        AreEqual(1, failures.Count, string.Join("\n", failures));
        StringAssert.Contains(failures[0], "VoterScope");
    }

    /// <summary>The scenario runner checks the hidden roles; the boss's vote counts twice.</summary>
    [TestMethod]
    public async Task AScenarioChecksTheHiddenRoles()
        => await new ScenarioRunner(ScenarioParser.Parse("small-items.yml", """
            name: small items
            mode: Mode
            setup:
              players:
                - { name: alice, role: User }
                - { name: bob, role: User }
                - { name: carol, role: User }
                - { name: boss, role: Boss }
            steps:
              - do: start
                expect: { scene: Vote, votings: { Pick: open } }
              # two votes each, the boss's vote counts twice
              - do: { vote: Pick, by: boss, target: bob }
              - do: { vote: Pick, by: alice, target: bob }
              - do: { vote: Pick, by: bob, target: carol }
              - do: { vote: Pick, by: carol, target: carol }
                expect: { scene: Sleep, votings: { Pick: closed, Everybody: open }, labels: { bob: [Picked] }, role_hidden: [bob] }
            """), typeof(Mode_Mode)).RunAsync();

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task AHiddenRoleStaysHiddenWhenTheRoomShowsTheRolesOfDisabledPlayers(bool allSeeRoleOfDead)
    {
        var (game, users, _) = await Start(allSeeRoleOfDead);
        var viewer = game.Users[game.TryGetId(users[1])!.Value].User;
        var targetId = game.TryGetId(users[0])!.Value;
        Type? Seen() => Character.GetSeenRole(game, null, viewer, targetId, users[0]);

        users[0].Enabled = false;
        AreEqual(allSeeRoleOfDead ? typeof(Character_User) : typeof(Character_Masked), Seen());

        _ = Werewolf.Theme.Tools.Add(game, users[0], new Label_Secret());
        Next(game);
        Next(game);
        IsTrue(users[0].RoleHidden);
        AreEqual(typeof(Character_Masked), Seen());
        // the player sees their own role
        AreEqual(typeof(Character_User), Character.GetSeenRole(game, null, game.Users[targetId].User, targetId, users[0]));
        // a disabled viewer who may see all roles
        game.DeadCanSeeAllRoles = true;
        users[1].Enabled = false;
        AreEqual(typeof(Character_User), Seen());
        users[1].Enabled = true;
        game.DeadCanSeeAllRoles = false;

        Werewolf.Theme.Tools.Remove<Label_Secret>(game, users[0]);
        Next(game);
        Next(game);
        IsFalse(users[0].RoleHidden);
        AreEqual(allSeeRoleOfDead ? typeof(Character_User) : typeof(Character_Masked), Seen());
    }
}
