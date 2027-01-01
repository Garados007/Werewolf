namespace Werewolf.Theme;

/// <summary>The result of <see cref="GameRoom.MoveSeat"/>.</summary>
public enum MoveSeatResult
{
    /// <summary>The seat moved, or it already was at that place.</summary>
    Moved,
    /// <summary>Only the leader may move the seat of another player.</summary>
    NotYourSeat,
    /// <summary>A game runs; the seats can only change in the lobby.</summary>
    NotInLobby,
    /// <summary>The user to move has no seat (not in the room, or the leader who doesn't play).</summary>
    NoSeat,
    /// <summary>The user to sit in front of has no seat.</summary>
    TargetHasNoSeat,
}
