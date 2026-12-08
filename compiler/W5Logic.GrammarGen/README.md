# W5Logic.GrammarGen – the grammar generator

A Roslyn source generator that reads one grammar file (`*.grammar`, as `AdditionalFiles`) with
the tokens and the syntax rules of a language, checks it, and writes the code of the language's
front end. It is modeled on [lelwel](https://github.com/0x2a-42/lelwel): one LL(1) grammar with
tree annotations, recursive descent plus Pratt parsing for expressions, error recovery derived
from the grammar.

Status: the generator writes the token kinds and the lexer. The parser and the syntax tree
follow.

## Using it

```xml
<ItemGroup>
  <ProjectReference Include="..\W5Logic.GrammarGen\W5Logic.GrammarGen.csproj"
    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <CompilerVisibleItemMetadata Include="AdditionalFiles" MetadataName="GrammarNamespace" />
  <CompilerVisibleItemMetadata Include="AdditionalFiles" MetadataName="GrammarName" />
  <AdditionalFiles Include="calc.grammar" GrammarNamespace="My.Calc" />
</ItemGroup>
```

`GrammarNamespace` defaults to the project's root namespace, `GrammarName` (used for the names of
the generated files) to the file name. The generated code is in that namespace:

- `SyntaxKind`: `None`, `EndOfFile`, `BadToken`, then every token (keywords, declared tokens,
  punctuation).
- `Lexer.Tokenize(text)` (all tokens including trivia, ending with `EndOfFile`),
  `Lexer.Next(text, position)`, `IsTrivia`, `IsDoc`, `IsKeyword`, `FixedText(kind)`,
  `Contextual` (contextual keyword → the token kind it is lexed as).

Problems of the grammar are compiler diagnostics (`GG####`) at their place in the grammar file:
in `dotnet build` and in the IDE. **With any error nothing is generated**; all problems are
reported, not only the first. `compiler/W5Logic.GrammarGen.Sample` is a small complete example.

## The grammar file

Comments start with `//`. Every declaration ends with `;`. The order of the token declarations
matters (see "Lexing"); the first syntax rule is the start rule.

### Tokens

```
fragment Letter  = [a-zA-Z_];                 // a reusable part of patterns, not a token
token    Name    = Letter (Letter | [0-9])*;
token    String  = '"' (~["\\\n] | '\\' .)* '"';
trivia   Space   = [ \t\r\n]+;                // skipped by the parser, kept in the tree
trivia   Comment = '/*' .*? '*/';             // non-greedy: ends at the first */
doc      Doc     = '///' ~[\n]*;              // trivia that is kept as documentation
keyword  let if else;                         // reserved words
contextual step target;                      // words that are keywords only where a rule uses them
```

Patterns:

| Pattern | Meaning |
|-|-|
| `'abc'` | the text; escapes `\n \r \t \f \0 \\ \' \" \uXXXX` |
| `[a-z_]` | one character of the class; escapes as above plus `\] \[ \- \^` |
| `~[\n]`, `~'x'` | one character not in the class |
| `.` | any character |
| `Name` | a fragment |
| `x y`, `x \| y`, `( … )` | sequence, alternative, group |
| `x*`, `x+`, `x?` | repetition (greedy) |
| `x*?`, `x+?` | non-greedy repetition: the token ends at its shortest match |

### Syntax rules

```
Program   = statements:Statement*;
Statement^ = Let | Print;                     // ^: no node of its own, the items go to the parent
Let       = 'let' name:Name '=' value:Expr ';';
Print     = 'print' value:Expr ';';           // 'print' is a contextual keyword
Expr      = left:Expr op:('*' | '/') right:Expr @Binary
          | left:Expr op:('+' | '-') right:Expr @Sum
          | left:Expr '^' right:Expr @Power right
          | left:Expr '==' right:Expr @Equal nonassoc
          | op:'-' value:Expr @Negate
          | value:Name @Variable
          | '(' value:Expr ')' @Group;
```

- Items: `'literal'` (a keyword, a contextual keyword or punctuation), a token name, a rule name,
  `( … | … )` groups, `?`, `*`, `+`.
- **Separated lists:** `item ** sep` (zero or more) and `item ++ sep` (one or more) are items
  separated by `sep`; a separator after the last item is allowed (`f(a, b,)`, `{ A, B, }`).
- **Literals:** a word must be declared as `keyword` or `contextual`. Punctuation becomes a token
  with a generated name: `==` → `EqualsEqualsToken`, `{` → `OpenBraceToken`, `#if` →
  `HashIfToken`. To choose the name, declare the token (`token EqEq = '==';`); the literal then
  refers to it.
- **Nodes:** a rule creates a node of its name, unless it has `^`. If an alternative names a node
  with `@Name`, the rule is a union: every alternative names its node or is a single rule. Several
  alternatives of a rule may name the same node (one `Binary` node for all operator levels).
- **Labels:** `name:item` makes the item a field of the node: a token, a choice of tokens, or one
  rule; under `*` or `+` a list. A label has one type in all alternatives of a node.
- **Pratt rules:** a rule with an alternative that starts with the rule itself. Its alternatives
  are operands (`value:Name`, prefix `'-' Expr`) or operators (infix `Expr op Expr`, postfix
  `Expr op`). **Earlier operator alternatives bind tighter.** Operators are left-associative;
  `right` and `nonassoc` after the node name change that (`a == b == c` is then an error).
- **Flags** after `@` (with or without a node name): `right`, `nonassoc`, and `prefer`: the
  alternative wins over the later alternatives of its rule on the tokens both can start with. It
  resolves a known LL(1) conflict on purpose and visibly, e.g. a statement-level `if` (no `;`) over
  an expression statement that could also start with `if`. Every other conflict is an error.

### Lexing

The lexer takes the longest match. On equal length the token declared first wins: keywords first,
then the tokens in file order, then punctuation. A token with a non-greedy pattern ends at its
shortest match; other tokens can still match longer text. A contextual keyword is lexed as an
ordinary token (e.g. `Name`); where a rule expects the contextual keyword, the parser checks the
text first, so the keyword wins over a plain `Name` at the same place. Text no token matches
becomes a `BadToken`: unknown characters in a row together, and an unfinished token up to where the
lexer stopped. A string that can't contain a line break stops at the line break, so an unterminated
string is one bad token on its line. Only if the input ends inside a token with a non-greedy pattern
(an unterminated block comment) does the bad token run to the end of the input.

The token patterns become one automaton: character classes, Thompson NFA, subset construction,
Hopcroft minimization. The lexer is direct-coded from the minimal automaton (one label per state,
a `switch` on the character per state, no tables).

## Checks

| Code | Problem |
|-|-|
| GG0001–GG0005 | reading the file: unexpected character, unterminated string or class, invalid escape, syntax, empty or invalid class |
| GG0100–GG0112 | names: undeclared, declared twice, unused (warning), undeclared word literal, fragment cycle, fragment or trivia in a rule, labels and nodes |
| GG0200–GG0204 | LL(1): alternatives that start alike, items whose start can also follow them (with an example of where the token follows), two empty alternatives, empty repetition, left recursion, Pratt operators |
| GG0300–GG0302 | tokens: never produced (shadowed), can match the empty text, contextual keyword not lexed as one token |

## Tests

`compiler/W5Logic.GrammarGen.Tests`: the reader (good and broken files), name resolution, FIRST/FOLLOW
on textbook grammars and every conflict kind, the automaton (priority, longest match, non-greedy,
bad tokens, minimality, minimized vs. unminimized), the generator in a `CSharpGeneratorDriver`
(compilable output, emitted lexer = reference automaton on random inputs, diagnostics in the
grammar file, no output on errors, caching, determinism) and a snapshot of the generated lexer
(`Snapshots/`, regenerate with `WW_GOLDEN_UPDATE=1`).
