using Test.Logic.Basic.WinLock.Mode;
using Test.Tools;
using Test.Tools.User;

namespace Test.Logic.Basic.WinLock;

/// <summary>
/// <c>unlock_win()</c>: the win <c>Always</c> is true from the start, but the mode calls
/// <c>unlock_win()</c>, so each game starts locked and ends only after the voting <c>Unlock</c>.
/// </summary>
[TestClass]
public class WinLockTest
{
    [TestMethod]
    public void TheModeLocksItsWins()
        => IsTrue(new Mode_Mode(null, new TestUserFactory()).LocksWin);

    [TestMethod]
    public async Task NobodyWinsBeforeTheUnlock()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(2);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        IsTrue(game.WinLocked);
        IsInstanceOfType<Scene_Wait>(game.Phase?.CurrentScene);

        // the next scene doesn't end the game either
        var voting = game.ExpectVoting<Voting_Unlock>();
        voting.FinishVoting(game);
        game.NextScene();
        IsNotNull(game.Phase);

        // the vote unlocks the wins: the game ends at the next scene
        voting = game.ExpectVoting<Voting_Unlock>();
        var user = game.GetCharacter<Character_User>(0);
        IsNull(voting.Vote(game, user, voting.Options.First().id));
        voting.FinishVoting(game);
        IsFalse(game.WinLocked);
        game.NextScene();
        IsNull(game.Phase);
        AreEqual(2, game.Winner?.winner.Length);
    }

    [TestMethod]
    public async Task EachGameStartsLocked()
    {
        var runner = new Runner<Mode_Mode>().InitChars<Character_User>(2);
        var game = runner.GameRoom;
        await game.StartGameAsync();
        game.WinLocked = false;
        await game.StopGameAsync(null);
        await game.StartGameAsync();
        IsTrue(game.WinLocked);
    }
}
