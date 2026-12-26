module MarkupTest exposing (suite)

import Expect
import Markup exposing (Block(..), Inline(..))
import Test exposing (Test, describe, test)


suite : Test
suite =
    describe "Markup.parse"
        [ test "plain text is one paragraph" <|
            \() ->
                Markup.parse "Some text."
                    |> Expect.equal [ Paragraph [ [ Plain "Some text." ] ] ]
        , test "a line break stays, an empty line starts a new paragraph" <|
            \() ->
                Markup.parse "one\ntwo\n\nthree"
                    |> Expect.equal
                        [ Paragraph [ [ Plain "one" ], [ Plain "two" ] ]
                        , Paragraph [ [ Plain "three" ] ]
                        ]
        , test "emphasis and strong" <|
            \() ->
                Markup.parse "a *b* c **d** e"
                    |> Expect.equal
                        [ Paragraph [ [ Plain "a ", Emphasis "b", Plain " c ", Strong "d", Plain " e" ] ] ]
        , test "a marker without a partner stays" <|
            \() ->
                Markup.parse "a *b* c *d"
                    |> Expect.equal [ Paragraph [ [ Plain "a ", Emphasis "b", Plain " c *d" ] ] ]
        , test "lines with a dash are a list, also right after a paragraph" <|
            \() ->
                Markup.parse "Choose:\n- **one**: a\n  - two\nAfter"
                    |> Expect.equal
                        [ Paragraph [ [ Plain "Choose:" ] ]
                        , BulletList [ [ Strong "one", Plain ": a" ], [ Plain "two" ] ]
                        , Paragraph [ [ Plain "After" ] ]
                        ]
        , test "empty lines at the start and the end make no blocks" <|
            \() ->
                Markup.parse "\n\ntext\n\n"
                    |> Expect.equal [ Paragraph [ [ Plain "text" ] ] ]
        , test "a dash without a space is text" <|
            \() ->
                Markup.parse "-5 points"
                    |> Expect.equal [ Paragraph [ [ Plain "-5 points" ] ] ]
        ]
