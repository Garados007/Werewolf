# Contributing Guidelines

*Pull requests, bug reports, and all other forms of contribution are welcomed and highly encouraged!* :octocat:

### Contents

- [Code of Conduct](#book-code-of-conduct)
- [Asking Questions](#bulb-asking-questions)
- [Opening an Issue](#inbox_tray-opening-an-issue)
- [Feature Requests](#love_letter-feature-requests)
- [Triaging Issues](#mag-triaging-issues)
- [Submitting Pull Requests](#repeat-submitting-pull-requests)
- [Writing Commit Messages](#memo-writing-commit-messages)
- [Code Review](#white_check_mark-code-review)
- [Coding Style](#nail_care-coding-style)
- [Building and Testing](#hammer-building-and-testing)
- [Game Texts and Translations](#speech_balloon-game-texts-and-translations)
- [Credits](#pray-credits)

> **This guide serves to set clear expectations for everyone involved with the project so that we can improve it together while also creating a welcoming space for everyone to participate. Following these guidelines will help ensure a positive experience for contributors and maintainers.**

## :book: Code of Conduct

Please review our [Code of Conduct](CODE_OF_CONDUCT.md). It is in effect at all times. We expect it to be honored by everyone who contributes to this project. Acting like an asshole will not be tolerated.

## :bulb: Asking Questions

See our [Support Guide](SUPPORT.md). In short, GitHub issues are not the appropriate place to debug your specific project, but should be reserved for filing bugs and feature requests.

## :inbox_tray: Opening an Issue

Before [creating an issue](https://help.github.com/en/github/managing-your-work-on-github/creating-an-issue), check if you are using the latest version of the project. If you are not up-to-date, see if updating fixes your issue first.

### :lock: Reporting Security Issues

Review our [Security Policy](SECURITY.md). **Do not** file a public issue for security vulnerabilities.

### :beetle: Bug Reports and Other Issues

A great way to contribute to the project is to send a detailed issue when you encounter a problem. We always appreciate a well-written, thorough bug report. :v:

In short, since you are most likely a developer, **provide a ticket that you would like to receive**.

- **Review the documentation and [Support Guide](SUPPORT.md)** before opening a new issue.

- **Do not open a duplicate issue!** Search through existing issues to see if your issue has previously been reported. If your issue exists, comment with any additional information you have. You may simply note "I have this problem too", which helps prioritize the most common problems and requests.

- **Prefer using [reactions](https://github.blog/2016-03-10-add-reactions-to-pull-requests-issues-and-comments/)**, not comments, if you simply want to "+1" an existing issue.

- **Fully complete the provided issue template.** The bug report template requests all the information we need to quickly and efficiently address your issue. Be clear, concise, and descriptive. Provide as much information as you can, including steps to reproduce, stack traces, compiler errors, library versions, OS versions, and screenshots (if applicable).

- **Use [GitHub-flavored Markdown](https://help.github.com/en/github/writing-on-github/basic-writing-and-formatting-syntax).** Especially put code blocks and console outputs in backticks (```). This improves readability.

## :love_letter: Feature Requests

Feature requests are welcome! While we will consider all requests, we cannot guarantee your request will be accepted. We want to avoid [feature creep](https://en.wikipedia.org/wiki/Feature_creep). Your idea may be great, but also out-of-scope for the project. If accepted, we cannot make any commitments regarding the timeline for implementation and release. However, you are welcome to submit a pull request to help!

- **Do not open a duplicate feature request.** Search for existing feature requests first. If you find your feature (or one very similar) previously requested, comment on that issue.

- **Fully complete the provided issue template.** The feature request template asks for all necessary information for us to begin a productive conversation.

- Be precise about the proposed outcome of the feature and how it relates to existing features. Include implementation details if possible.

## :mag: Triaging Issues

You can triage issues which may include reproducing bug reports or asking for additional information, such as version numbers or reproduction instructions. Any help you can provide to quickly resolve an issue is very much appreciated!

## :repeat: Submitting Pull Requests

We **love** pull requests! Before [forking the repo](https://help.github.com/en/github/getting-started-with-github/fork-a-repo) and [creating a pull request](https://help.github.com/en/github/collaborating-with-issues-and-pull-requests/proposing-changes-to-your-work-with-pull-requests) for non-trivial changes, it is usually best to first open an issue to discuss the changes, or discuss your intended approach for solving the problem in the comments for an existing issue.

All changes go through a pull request. Nobody pushes directly to the protected branches, and only the maintainer merges.

*Note: All contributions will be licensed under the project's license.*

- **Smaller is better.** Submit **one** pull request per bug fix or feature. A pull request should contain isolated changes pertaining to a single bug fix or feature implementation. **Do not** refactor or reformat code that is unrelated to your change. It is better to **submit many small pull requests** rather than a single large one. Enormous pull requests will take enormous amounts of time to review, or may be rejected altogether.

- **Coordinate bigger changes.** For large and non-trivial changes, open an issue to discuss a strategy with the maintainers. Otherwise, you risk doing a lot of work for nothing!

- **Prioritize understanding over cleverness.** Write code clearly and concisely. Remember that source code usually gets written once and read often. Ensure the code is clear to the reader. The purpose and logic should be obvious to a reasonably skilled developer, otherwise you should add a comment that explains it.

- **Follow existing coding style and conventions.** Keep your code consistent with the style, formatting, and conventions in the rest of the code base. The basic formatting rules are in [`.editorconfig`](.editorconfig). Consistency makes it easier to review and modify in the future.

- **Include test coverage.** Add tests when possible, especially for changes to the game rules. Follow existing patterns for implementing tests (see [Building and Testing](#hammer-building-and-testing)).

- **Add documentation.** Document your changes with code doc comments or in existing guides.

- **Pick the right target branch.** The live server runs `main`, so `main` only gets hotfixes, security fixes and dependency updates. Work for the next major release (5.0) targets the `v5` branch once it exists. If you are unsure, ask in the issue first. [Submit your pull request](https://help.github.com/en/github/collaborating-with-issues-and-pull-requests/creating-a-pull-request-from-a-fork) against that branch.

- **Name your branch after its purpose:** `feature/...`, `fix/...` or `chore/...`. Branch names must **not** start with `v` (these are reserved for release branches).

- **Link the issue.** Write `Closes #123` in the pull request description for each issue it fixes (or `Part of #123` for a partial fix), so the issue is closed when the pull request is merged.

- **[Resolve any merge conflicts](https://help.github.com/en/github/collaborating-with-issues-and-pull-requests/resolving-a-merge-conflict-on-github)** that occur.

- **Promptly address any CI failures**. If your pull request fails to build or pass tests, please push another commit to fix it.

- Write code, comments and documentation in English. When writing comments, use properly constructed sentences, including punctuation.

- Use spaces, not tabs (4 spaces in C# and Elm).

## :memo: Writing Commit Messages

Please [write a great commit message](https://chris.beams.io/posts/git-commit/).

1. Separate subject from body with a blank line
1. Limit the subject line to 50 characters
1. Capitalize the subject line
1. Do not end the subject line with a period
1. Use the imperative mood in the subject line (example: "Fix networking issue")
1. Wrap the body at about 72 characters
1. Use the body to explain **why**, *not what and how* (the code shows that!)
1. Prefix the subject with the area of the change and a colon. Areas used in this repo: `Server`, `UI`, `Logic`, `Generator`, `Language`, `Tools`, `CI`, `Docker`. (examples: "Server: Harden the maintenance endpoint", "Logic: Disable killed characters in a KillCharacter sequence")

```
Area: Short summary of changes in 50 chars or less

Add a more detailed explanation here, if necessary. Possibly give
some background about the issue being fixed, etc. The body of the
commit message can be several paragraphs. Further paragraphs come
after blank lines and please do proper word-wrap.

Wrap it to about 72 characters or so. In some contexts,
the first line is treated as the subject of the commit and the
rest of the text as the body. The blank line separating the summary
from the body is critical (unless you omit the body entirely);
various tools like `log`, `shortlog` and `rebase` can get confused
if you run the two together.

Explain the problem that this commit is solving. Focus on why you
are making this change as opposed to how or what. The code explains
how or what. Reviewers and your future self can read the patch,
but might not understand why a particular solution was implemented.
Are there side effects or other unintuitive consequences of this
change? Here's the place to explain them.

 - Bullet points are okay, too

 - A hyphen or asterisk should be used for the bullet, preceded
   by a single space, with blank lines in between

Note the fixed or relevant GitHub issues at the end:

Closes: #123
See also: #456, #789
```

## :white_check_mark: Code Review

- **Review the code, not the author.** Look for and suggest improvements without disparaging or insulting the author. Provide actionable feedback and explain your reasoning.

- **You are not your code.** When your code is critiqued, questioned, or constructively criticized, remember that you are not your code. Do not take code review personally.

- **Always do your best.** No one writes bugs on purpose. Do your best, and learn from your mistakes.

- Kindly note any violations to the guidelines specified in this document.

## :nail_care: Coding Style

Consistency is the most important. Following the existing style, formatting, and naming conventions of the file you are modifying and of the overall project. Failure to do so will result in a prolonged review process that has to focus on updating the superficial aspects of your code, rather than improving its functionality and performance.

For example, if all private properties are prefixed with an underscore `_`, then new ones you add should be prefixed in the same way. Or, if methods are named using camelcase, like `thisIsMyNewMethod`, then do not diverge from that by writing `this_is_my_new_method`. You get the idea. If in doubt, please ask or search the codebase for something similar.

The basic formatting rules (indentation, charset, trailing whitespace, analyzer severities for C#) are in [`.editorconfig`](.editorconfig); most editors pick it up automatically. Line endings are normalized by [`.gitattributes`](.gitattributes). Elm code is checked with [`elm-review`](https://package.elm-lang.org/packages/jfmengels/elm-review/latest/) in CI (configuration in [`ui/review/`](ui/review/)). elm-format can't be configured, so the project's own rule [`NoMultilineLeftPipe`](ui/review/src/NoMultilineLeftPipe.elm) asks for a `|>` chain instead of a multi-line `<|` chain; `npx elm-review@2.13.5 --fix-all` (in `ui/`) rewrites them.

## :hammer: Building and Testing

The [Dev-Howto](https://github.com/Garados007/Werewolf/wiki/Dev-Howto) page in the wiki describes how to set up a local development environment. You need the .NET SDK (see [`global.json`](global.json)), Java (to generate the parser of the logic compiler) and Elm 0.19.3 for the UI. Clone with submodules (`git clone --recursive`, or `git submodule update --init` afterwards); the language validation needs the flag icons from `content/vendor`.

Each game mode group lives in its own folder in [`modes`](modes): the rules in `modes/<group>/logic`, the texts in `modes/<group>/lang/<Mode>` and the images in `modes/<group>/img/<Mode>`. The game rules of [`modes/werewolf/logic`](modes/werewolf/logic) are written in the w5logic language ([wiki](https://github.com/Garados007/Werewolf/wiki/LogicLanguage)). Each group is built into one assembly `Theme.<group>.dll` (all real modes of the group); its project file is generated by [`modes/generate-projects.sh`](modes/generate-projects.sh), the shared settings are in [`modes/Directory.Build.props`](modes/Directory.Build.props). The build compiles the rules to C# with [`compiler/W5Logic.Cli`](compiler/W5Logic.Cli) (the compiler itself is [`compiler/W5Logic.Core`](compiler/W5Logic.Core)).

Before you open a pull request, run the same checks as the CI ([`.github/workflows/tests.yml`](.github/workflows/tests.yml)):

```bash
# 1. generate the parser of the logic compiler (once, and after grammar changes)
cd compiler/LogicCompiler/grammar
java -jar ../antlr-4.13.1-complete.jar -message-format vs2005 -long-messages -Werror \
    -Dlanguage=CSharp -no-listener -package LogicCompiler.Grammar W5LogicLexer.g4 W5LogicParser.g4
cd ../../..

# 2. write the project files of the mode groups (once, and after adding a mode group)
bash modes/generate-projects.sh

# 3. build and test everything (the mode group projects compile their logic as part of the build)
dotnet test

# 4. validate the language files against the logic (the info file comes from the build above);
#    this also writes the texts and images of the modes into content/lang and content/img
dotnet run --project tools/LangConv/LangConv.csproj -- -d content/lang --mode modes/werewolf/obj/w5logic/werewolf.json

# 5. UI checks in ui/, the Elm project (needs Node.js and Elm 0.19.3); drop --validate to format the files
cd ui
npx elm-format@0.8.8 --elm-version=0.19 --validate common dev game translation vendor tests review/src
npx elm-review@2.13.5
npx elm-test@0.19.3-0
cd ..
node --test "ui/test/*.test.js"
```

Changes to the game rules need a test in [`server/Test.Logic`](server/Test.Logic) that plays the affected scenario. UI changes must be formatted with elm-format 0.8.8, build with `elm make` and pass `elm-review` and the Elm unit tests in [`ui/tests`](ui/tests) (see the `elm build` job in the workflow). New logic in the UI (decoders, encoders, state updates, helpers) needs a test there; views don't. Server messages for decoder tests go into [`ui/tests/Fixtures.elm`](ui/tests/Fixtures.elm), ideally recorded from a local server (`tools/e2e/play-bots.mjs --dump <file>`).

## :speech_balloon: Game Texts and Translations

All texts the players see live in YAML files: the texts of the game in [`content/lang/raw`](content/lang/raw), the texts of a mode in `modes/<group>/lang/<Mode>` (see the [LanguageSystem](https://github.com/Garados007/Werewolf/wiki/LanguageSystem) wiki page). German is the original language of the game.

- **New roles, phases, votings, labels and other game texts need German _and_ English texts** (`*.de.yml` and `*.en.yml`). The language validation above fails if a text the game logic uses is missing in an enabled language (listed in [`index.yml`](content/lang/raw/index.yml)).
- If you are unsure about a translation, mention it in the pull request.

## [No Brown M&M's](https://en.wikipedia.org/wiki/Van_Halen#Contract_riders)

If you are reading this, bravo dear user and (hopefully) contributor for making it this far! You are awesome. :100:

To confirm that you have read this guide and are following it as best as possible, **include this emoji at the top** of your issue or pull request: :wolf: `:wolf:`

## :pray: Credits

Written by [@jessesquires](https://github.com/jessesquires). Modified to the project needs by [@Garados007](https://github.com/garados007).
