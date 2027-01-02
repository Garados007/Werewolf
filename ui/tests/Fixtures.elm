module Fixtures exposing
    ( addParticipant
    , addVoting
    , chatEvent
    , chatEventRoom
    , chatServiceMessagePhase
    , chatServiceMessageVote
    , enterMaintenance
    , errorMessage
    , gameEnd
    , gameEndWithFactions
    , gameStart
    , getJoinToken
    , multiPlayerNotification
    , nextPhase
    , onLeaderChanged
    , onRoleInfoChanged
    , onRoleInfoChangedUnknownRole
    , onlineNotification
    , playerNotification
    , prontoJoinToken
    , prontoServerInfo
    , prontoTargetHost
    , removeParticipant
    , removeVoting
    , removeVotingVote
    , seatsChanged
    , sendChatRooms
    , sendGameDataLobby
    , sendGameDataRunning
    , sendSequences
    , sendSequencesEmpty
    , sendStage
    , sendStats
    , setGameConfig
    , setUserConfig
    , setVotingTimeout
    , setVotingVote
    , submitRoles
    , success
    )

{-| JSON as the server and Pronto send it, for the decoder and model tests.

Recorded on 2026-12-04 from a local server (`main` after #98) and a local Pronto
(`.claude/scripts/run-local.sh`) during bot games. Events the recording did not
contain are written after the server class named in their comment. User ids are the
recorded ones; `+` in avatar strings was `\u002B` on the wire.

-}


{-| The first frame of a lobby leader (no game running).
-}
sendGameDataLobby : String
sendGameDataLobby =
    """
    {
        "$type": "SendGameData",
        "_tag": null,
        "game": {
            "leader": "6b11f72dba3ba947edfb2271",
            "seats": [ "6b11f72dba3ba947edfb2271", "6b11f72dba3ba947edfb2272" ],
            "phase": null,
            "users": {
                "6b11f72dba3ba947edfb2272": {
                    "role": null,
                    "user": {
                        "id": "6b11f72dba3ba947edfb2272",
                        "name": "Alice",
                        "img": "@U7UxTQGjgr1mtLGCuXaQ",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": false,
                    "online-counter": 0,
                    "last-online-change": "0001-01-01T00:00:00"
                },
                "6b11f72dba3ba947edfb2271": {
                    "role": null,
                    "user": {
                        "id": "6b11f72dba3ba947edfb2271",
                        "name": "Leader",
                        "img": "@XA9VM7APyk/XvkGRpXib",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:11:42.203001Z"
                }
            },
            "winner": null,
            "config": {},
            "leader-is-player": true,
            "dead-can-see-all-roles": true,
            "all-can-see-role-of-dead": false,
            "autostart-votings": true,
            "autofinish-votings": false,
            "voting-timeout": true,
            "autofinish-rounds": true,
            "theme": [
                "Theme.werewolf.Mode_BasicWerewolf",
                "default"
            ],
            "sequences": [],
            "auto-skip": true,
            "chats": {
                "scene": {
                    "can-read": true,
                    "can-write": true
                },
                "rooms": []
            }
        },
        "user": "6b11f72dba3ba947edfb2271",
        "user-config": {
            "theme": "#333333",
            "background": "",
            "language": "en"
        }
    }
    """


{-| After a reconnect during the daily vote.
-}
sendGameDataRunning : String
sendGameDataRunning =
    """
    {
        "$type": "SendGameData",
        "_tag": null,
        "game": {
            "leader": "6b11f889db3fbf6d47961e8e",
            "seats": [
                "6b11f889db3fbf6d47961e8e", "6b11f889db3fbf6d47961e8f", "6b11f889db3fbf6d47961e90", "6b11f889db3fbf6d47961e91",
                "6b11f889db3fbf6d47961e92", "6b11f889db3fbf6d47961e93", "6b11f889db3fbf6d47961e94", "6b11f889db3fbf6d47961e95"
            ],
            "phase": {
                "lang-id": "DailyVote",
                "stage": {
                    "lang-id": "DailyVote",
                    "background-id": "/content/img/stage/Werewolf.Theme.Default.Stages.DayStage/background-day.png",
                    "theme": "#34a3fe"
                },
                "voting": [
                    {
                        "id": "73",
                        "lang-id": "DailyVoting",
                        "started": true,
                        "can-vote": true,
                        "max-voter": 6,
                        "timeout": "2026-12-03T23:18:28.3091463Z",
                        "options": {
                            "0": {
                                "lang-id": "character",
                                "vars": {
                                    "name": "Bob"
                                },
                                "user": []
                            },
                            "1": {
                                "lang-id": "character",
                                "vars": {
                                    "name": "Alice"
                                },
                                "user": [
                                    "6b11f889db3fbf6d47961e8f"
                                ]
                            },
                            "2": {
                                "lang-id": "character",
                                "vars": {
                                    "name": "Eve"
                                },
                                "user": [
                                    "6b11f889db3fbf6d47961e92"
                                ]
                            },
                            "3": {
                                "lang-id": "character",
                                "vars": {
                                    "name": "Carol"
                                },
                                "user": []
                            },
                            "4": {
                                "lang-id": "character",
                                "vars": {
                                    "name": "Dave"
                                },
                                "user": [
                                    "6b11f889db3fbf6d47961e90",
                                    "6b11f889db3fbf6d47961e91"
                                ]
                            },
                            "5": {
                                "lang-id": "character",
                                "vars": {
                                    "name": "Frank"
                                },
                                "user": [
                                    "6b11f889db3fbf6d47961e93"
                                ]
                            }
                        }
                    }
                ]
            },
            "users": {
                "6b11f889db3fbf6d47961e90": {
                    "role": {
                        "tags": [],
                        "role": null,
                        "enabled": true
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e90",
                        "name": "Bob",
                        "img": "@OZG4JGKjES/OryBxt1Ac",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:17:30.0295942Z"
                },
                "6b11f889db3fbf6d47961e94": {
                    "role": {
                        "tags": [
                            "Killed"
                        ],
                        "role": null,
                        "enabled": false
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e94",
                        "name": "Grace",
                        "img": "@iyT8mPuDQ1xsjLW25VNL",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:17:30.0292526Z"
                },
                "6b11f889db3fbf6d47961e8e": {
                    "role": {
                        "tags": [],
                        "role": "Hunter",
                        "enabled": true
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e8e",
                        "name": "Alice",
                        "img": "@QBU4pOpzFXOWR+S9OQG+",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 2,
                    "last-online-change": "2026-12-03T23:17:43.3243365Z"
                },
                "6b11f889db3fbf6d47961e93": {
                    "role": {
                        "tags": [],
                        "role": null,
                        "enabled": true
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e93",
                        "name": "Eve",
                        "img": "@OdVVkc4TqDt587zAReKv",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:17:30.0296324Z"
                },
                "6b11f889db3fbf6d47961e95": {
                    "role": {
                        "tags": [
                            "Killed"
                        ],
                        "role": null,
                        "enabled": false
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e95",
                        "name": "Heidi",
                        "img": "@qoT0SyUb+oi3A7/npdPK",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:17:30.0290976Z"
                },
                "6b11f889db3fbf6d47961e8f": {
                    "role": {
                        "tags": [],
                        "role": null,
                        "enabled": true
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e8f",
                        "name": "Carol",
                        "img": "@FpPSA1xlEe9lVnbChRf8",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:17:30.0292505Z"
                },
                "6b11f889db3fbf6d47961e92": {
                    "role": {
                        "tags": [],
                        "role": null,
                        "enabled": true
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e92",
                        "name": "Dave",
                        "img": "@UWfufcOnBxZskQHabo5s",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:17:30.0293793Z"
                },
                "6b11f889db3fbf6d47961e91": {
                    "role": {
                        "tags": [
                            "Major"
                        ],
                        "role": null,
                        "enabled": true
                    },
                    "user": {
                        "id": "6b11f889db3fbf6d47961e91",
                        "name": "Frank",
                        "img": "@W1K4FW6IWuq8vb/RJaFA",
                        "is-guest": true,
                        "stats": {
                            "win-games": 0,
                            "killed": 0,
                            "loose-games": 0,
                            "leader": 0,
                            "level": 0,
                            "current-xp": 0,
                            "max-xp": 40
                        }
                    },
                    "is-online": true,
                    "online-counter": 1,
                    "last-online-change": "2026-12-03T23:17:30.0295209Z"
                }
            },
            "winner": null,
            "config": {
                "Witch": 1,
                "Villager": 3,
                "Hunter": 1,
                "Oracle": 1,
                "Werewolf": 2
            },
            "leader-is-player": true,
            "dead-can-see-all-roles": true,
            "all-can-see-role-of-dead": false,
            "autostart-votings": true,
            "autofinish-votings": false,
            "voting-timeout": true,
            "autofinish-rounds": true,
            "theme": [
                "Theme.werewolf.Mode_BasicWerewolf",
                "default"
            ],
            "sequences": [],
            "auto-skip": false,
            "chats": {
                "scene": {
                    "can-read": true,
                    "can-write": true
                },
                "rooms": [
                    {
                        "id": 1,
                        "name": "dead",
                        "can-write": false,
                        "members": ["6b11f889db3fbf6d47961e8e"]
                    }
                ]
            }
        },
        "user": "6b11f889db3fbf6d47961e8e",
        "user-config": {
            "theme": "#333333",
            "background": "",
            "language": "en"
        }
    }
    """


submitRoles : String
submitRoles =
    """
    {
        "$type": "submit-roles",
        "_tag": null,
        "roles": {
            "Theme.werewolf.Mode_BasicWerewolf": [
                "Villager",
                "Werewolf",
                "Amor",
                "Angel",
                "Girl",
                "Healer",
                "Hunter",
                "Idiot",
                "OldMan",
                "Oracle",
                "PureSoul",
                "ScapeGoat",
                "ThreeBrothers",
                "TwoSisters",
                "Witch",
                "Flutist"
            ]
        }
    }
    """


setGameConfig : String
setGameConfig =
    """
    {
        "$type": "SetGameConfig",
        "config": {
            "Witch": 1,
            "Villager": 3,
            "Hunter": 1,
            "Oracle": 1,
            "Werewolf": 2
        },
        "leader-is-player": true,
        "dead-can-see-all-roles": true,
        "all-can-see-role-of-dead": false,
        "autostart-votings": true,
        "autofinish-votings": false,
        "voting-timeout": true,
        "autofinish-rounds": true,
        "theme": [
            "Theme.werewolf.Mode_BasicWerewolf",
            "default"
        ]
    }
    """


{-| Only the own role is known.
-}
gameStart : String
gameStart =
    """
    {
        "$type": "GameStart",
        "participants": {
            "6b11f6bbba3ba947edfb2270": {
                "tags": [],
                "role": null,
                "enabled": true
            },
            "6b11f6bbba3ba947edfb226b": {
                "tags": [],
                "role": null,
                "enabled": true
            },
            "6b11f6bbba3ba947edfb226c": {
                "tags": [],
                "role": null,
                "enabled": true
            },
            "6b11f6bbba3ba947edfb226f": {
                "tags": [],
                "role": null,
                "enabled": true
            },
            "6b11f6bbba3ba947edfb226d": {
                "tags": [],
                "role": "Villager",
                "enabled": true
            },
            "6b11f6bbba3ba947edfb2269": {
                "tags": [],
                "role": null,
                "enabled": true
            },
            "6b11f6bbba3ba947edfb226a": {
                "tags": [],
                "role": null,
                "enabled": true
            },
            "6b11f6bbba3ba947edfb226e": {
                "tags": [],
                "role": null,
                "enabled": true
            }
        }
    }
    """


nextPhase : String
nextPhase =
    """
    {
        "$type": "NextPhase",
        "phase": {
            "lang-id": "OracleView"
        }
    }
    """


addVoting : String
addVoting =
    """
    {
        "$type": "AddVoting",
        "voting": {
            "id": "8",
            "lang-id": "MajorSelection",
            "started": true,
            "can-vote": true,
            "max-voter": 6,
            "timeout": "2026-12-03T23:14:26.6549791Z",
            "options": {
                "0": {
                    "lang-id": "character",
                    "vars": {
                        "name": "Heidi"
                    },
                    "user": []
                },
                "1": {
                    "lang-id": "character",
                    "vars": {
                        "name": "Dave"
                    },
                    "user": []
                },
                "2": {
                    "lang-id": "character",
                    "vars": {
                        "name": "Alice"
                    },
                    "user": []
                },
                "3": {
                    "lang-id": "character",
                    "vars": {
                        "name": "Eve"
                    },
                    "user": []
                },
                "4": {
                    "lang-id": "character",
                    "vars": {
                        "name": "Grace"
                    },
                    "user": []
                },
                "5": {
                    "lang-id": "character",
                    "vars": {
                        "name": "Frank"
                    },
                    "user": []
                }
            }
        }
    }
    """


setVotingVote : String
setVotingVote =
    """
    {
        "$type": "SetVotingVote",
        "voting": "10",
        "option": "1",
        "voter": "6b11f6bbba3ba947edfb226c"
    }
    """


setVotingTimeout : String
setVotingTimeout =
    """
    {
        "$type": "SetVotingTimeout",
        "id": "10",
        "timeout": "2026-12-03T23:14:28.2925698Z"
    }
    """


removeVoting : String
removeVoting =
    """
    {
        "$type": "RemoveVoting",
        "id": "10"
    }
    """


onRoleInfoChanged : String
onRoleInfoChanged =
    """
    {
        "$type": "OnRoleInfoChanged",
        "id": "6b11f6bbba3ba947edfb226b",
        "enabled": false,
        "tags": [
            "HasHealPotion",
            "Killed"
        ],
        "role": "Witch"
    }
    """


onRoleInfoChangedUnknownRole : String
onRoleInfoChangedUnknownRole =
    """
    {
        "$type": "OnRoleInfoChanged",
        "id": "6b11f6bbba3ba947edfb226b",
        "enabled": true,
        "tags": [],
        "role": null
    }
    """


playerNotification : String
playerNotification =
    """
    {
        "$type": "PlayerNotification",
        "text-id": "KilledAtNight",
        "player": [
            "6b11f6bbba3ba947edfb226b",
            "6b11f6bbba3ba947edfb226f"
        ]
    }
    """


sendSequences : String
sendSequences =
    """
    {
        "$type": "SendSequences",
        "sequences": [
            {
                "name": "HunterKill",
                "step-name": "vote",
                "step-index": 1,
                "step-max": 1,
                "target": "Frank"
            },
            {
                "name": "MajorInheritance",
                "step-name": "vote",
                "step-index": 1,
                "step-max": 1,
                "target": "Heidi"
            }
        ],
        "auto-skip": true
    }
    """


sendSequencesEmpty : String
sendSequencesEmpty =
    """
    {
        "$type": "SendSequences",
        "sequences": [],
        "auto-skip": true
    }
    """


chatServiceMessageVote : String
chatServiceMessageVote =
    """
    {
        "$type": "ChatServiceMessage",
        "key": "Werewolf.Theme.Chats.SetVotingVoteLog",
        "epic": false,
        "args": {
            "voting": [
                "Voting",
                "MajorSelection"
            ],
            "voter": [
                "User",
                "6b11f6bbba3ba947edfb226e"
            ],
            "option": [
                "VotingOption",
                "character",
                [
                    "MajorSelection"
                ],
                {
                    "name": "Heidi"
                }
            ]
        }
    }
    """


chatServiceMessagePhase : String
chatServiceMessagePhase =
    """
    {
        "$type": "ChatServiceMessage",
        "key": "Werewolf.Theme.Chats.NextPhaseLog",
        "epic": true,
        "args": {
            "phase": [
                "Phase",
                "OracleView"
            ]
        }
    }
    """


{-| A game end with the name of the win and the final factions.
-}
gameEndWithFactions : String
gameEndWithFactions =
    """
    {
        "$type": "GameEnd",
        "winner": [ "a", "b" ],
        "win": "OnlyVillager",
        "factions": { "a": "Village", "b": "Village", "c": "Wolves" },
        "role-paths": { "c": [ "Thief", "Werewolf" ] },
        "spares": { "c": [ "Villager", "Villager" ] },
        "unused": [ "Werewolf" ]
    }
    """


gameEnd : String
gameEnd =
    """
    {
        "$type": "GameEnd",
        "winner": [
            "6b11f6bbba3ba947edfb226b",
            "6b11f6bbba3ba947edfb226f",
            "6b11f6bbba3ba947edfb226d",
            "6b11f6bbba3ba947edfb2269",
            "6b11f6bbba3ba947edfb226a",
            "6b11f6bbba3ba947edfb226e"
        ]
    }
    """


sendStats : String
sendStats =
    """
    {
        "$type": "SendStats",
        "stats": {
            "6b11f6bbba3ba947edfb2270": {
                "win-games": 0,
                "killed": 1,
                "loose-games": 1,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            },
            "6b11f6bbba3ba947edfb226b": {
                "win-games": 2,
                "killed": 2,
                "loose-games": 0,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            },
            "6b11f6bbba3ba947edfb226c": {
                "win-games": 0,
                "killed": 2,
                "loose-games": 2,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            },
            "6b11f6bbba3ba947edfb226f": {
                "win-games": 2,
                "killed": 2,
                "loose-games": 0,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            },
            "6b11f6bbba3ba947edfb226d": {
                "win-games": 2,
                "killed": 2,
                "loose-games": 0,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            },
            "6b11f6bbba3ba947edfb2269": {
                "win-games": 2,
                "killed": 0,
                "loose-games": 0,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            },
            "6b11f6bbba3ba947edfb226a": {
                "win-games": 2,
                "killed": 2,
                "loose-games": 0,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            },
            "6b11f6bbba3ba947edfb226e": {
                "win-games": 2,
                "killed": 2,
                "loose-games": 0,
                "leader": 0,
                "level": 0,
                "current-xp": 0,
                "max-xp": 40
            }
        }
    }
    """


onlineNotification : String
onlineNotification =
    """
    {
        "$type": "OnlineNotification",
        "user": "6b11f6bbba3ba947edfb226d",
        "online": true,
        "counter": 1,
        "last-changed": "2026-12-03T23:09:47.6209842Z"
    }
    """


addParticipant : String
addParticipant =
    """
    {
        "$type": "AddParticipant",
        "id": "6b11f72eba3ba947edfb2273",
        "name": "Bob",
        "img": "@I22uXeAdIGrn5Jci90VA",
        "is-guest": true,
        "stats": {
            "win-games": 0,
            "killed": 0,
            "loose-games": 0,
            "leader": 0,
            "level": 0,
            "current-xp": 0,
            "max-xp": 40
        }
    }
    """


{-| A message in the chat room 2 (the night room of `sendChatRooms`).
-}
chatEventRoom : String
chatEventRoom =
    """
    {
        "$type": "ChatEvent",
        "sender": "6b11f889db3fbf6d47961e8e",
        "phase": "Witch",
        "room": 2,
        "message": "who dies?",
        "can-send": true
    }
    """


{-| At night: the scene chat is closed, the witch writes in her own room and reads the room of
the dead.
-}
sendChatRooms : String
sendChatRooms =
    """
    {
        "$type": "SendChatRooms",
        "chats": {
            "scene": {
                "can-read": true,
                "can-write": false
            },
            "rooms": [
                {
                    "id": 1,
                    "name": "dead",
                    "can-write": false,
                    "members": []
                },
                {
                    "id": 2,
                    "name": "night",
                    "can-write": true,
                    "members": ["6b11f889db3fbf6d47961e8e"]
                }
            ]
        }
    }
    """


chatEvent : String
chatEvent =
    """
    {
        "$type": "ChatEvent",
        "sender": "6b11f72dba3ba947edfb2271",
        "phase": null,
        "message": "hello",
        "can-send": true
    }
    """


getJoinToken : String
getJoinToken =
    """
    {
        "$type": "GetJoinToken",
        "_tag": null,
        "token": "P8A9",
        "alive-until": "2026-12-03T23:26:43.7566585Z"
    }
    """


errorMessage : String
errorMessage =
    """
    {
        "$type": "ErrorMessage",
        "_tag": "t5",
        "error": "player is not a participant"
    }
    """


onLeaderChanged : String
onLeaderChanged =
    """
    {
        "$type": "OnLeaderChanged",
        "leader": "6b11f72dba3ba947edfb2272"
    }
    """


{-| Not recorded; shape from `server/Werewolf.Theme.Base/Events/SeatsChanged.cs`.
-}
seatsChanged : String
seatsChanged =
    """
    {
        "$type": "SeatsChanged",
        "seats": [ "6b11f72dba3ba947edfb2272", "6b11f72dba3ba947edfb2271" ]
    }
    """


{-| Not recorded; shape from `server/Werewolf.Theme.Base/Events/RemoveParticipant.cs`.
-}
removeParticipant : String
removeParticipant =
    """
    {
        "$type": "RemoveParticipant",
        "id": "6b11f72eba3ba947edfb2273"
    }
    """


{-| Not recorded; shape from `server/Werewolf.Theme.Base/Events/SetUserConfig.cs`.
-}
setUserConfig : String
setUserConfig =
    """
    {
        "$type": "SetUserConfig",
        "user-config": {
            "theme": "#336699",
            "background": "/content/img/bg.png",
            "language": "de"
        }
    }
    """


{-| Not recorded; shape from `server/Werewolf.Theme.Base/Events/SendStage.cs`.
-}
sendStage : String
sendStage =
    """
    {
        "$type": "SendStage",
        "lang-id": "DailyVote",
        "background-id": "/content/img/stage/Werewolf.Theme.Default.Stages.DayStage/background-day.png",
        "theme": "#34a3fe"
    }
    """


{-| Not recorded; shape from `server/Werewolf.Theme.Base/Events/MultiPlayerNotification.cs`.
-}
multiPlayerNotification : String
multiPlayerNotification =
    """
    {
        "$type": "MultiPlayerNotification",
        "notifications": {
            "KilledAtNight": [
                "6b11f6bbba3ba947edfb226b"
            ],
            "HunterKill": [
                "6b11f6bbba3ba947edfb226f",
                "6b11f6bbba3ba947edfb226d"
            ]
        }
    }
    """


{-| Not recorded; shape from `server/Werewolf.Theme.Base/Events/RemoveVotingVote.cs`.
-}
removeVotingVote : String
removeVotingVote =
    """
    {
        "$type": "RemoveVotingVote",
        "voting": "10",
        "option": "1",
        "voter": "6b11f6bbba3ba947edfb226c"
    }
    """


{-| Not recorded; shape from `server/Werewolf/Game/Events/EnterMaintenance.cs`.
-}
enterMaintenance : String
enterMaintenance =
    """
    {
        "$type": "EnterMaintenance",
        "reason": "update",
        "forced-shutdown": "2026-12-03T23:45:00Z"
    }
    """


{-| Not recorded; shape from `server/Werewolf/Game/Events/Success.cs`.
-}
success : String
success =
    """
    {
        "$type": "Success",
        "_tag": "t1"
    }
    """


{-| Pronto: `GET /v1/new?game=werewolf&developer=false&fallback=true`.
-}
prontoTargetHost : String
prontoTargetHost =
    """
    {
        "id": "ca4935693fe4412b80dde5d9d19da8fd",
        "api-uri": "http://localhost:18110",
        "game-uri": "http://localhost:18110"
    }
    """


{-| Pronto: `GET /v1/info/<id>`.
-}
prontoServerInfo : String
prontoServerInfo =
    """
    {
        "id": "ca4935693fe4412b80dde5d9d19da8fd",
        "last-seen": "2026-12-03 23:13:04.254204",
        "last-seen-sec": 23.014002,
        "info": {
            "name": "LOCAL dev",
            "uri": "http://localhost:18110",
            "developer": false,
            "fallback": false,
            "full": false,
            "maintenance": false,
            "max-clients": null,
            "games": [
                {
                    "name": "werewolf",
                    "uri": "http://localhost:18110",
                    "rooms": 1,
                    "max-rooms": null,
                    "clients": 0
                }
            ]
        }
    }
    """


{-| Pronto: `GET /v1/token/<code>`.
-}
prontoJoinToken : String
prontoJoinToken =
    """
    {
        "server": "ca4935693fe4412b80dde5d9d19da8fd",
        "game": "werewolf",
        "lobby": "oBI9VlExOf5PlkRDERxqZdcT",
        "api-uri": "http://localhost:18110",
        "game-uri": "http://localhost:18110"
    }
    """
