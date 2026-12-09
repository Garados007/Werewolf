# W5Logic.GrammarGen – the grammar generator

A Roslyn source generator that reads one grammar file (`*.grammar`, as `AdditionalFiles`) with
the tokens and the syntax rules of a language, checks it, and writes the code of the language's
front end. It is modeled on [lelwel](https://github.com/0x2a-42/lelwel): one LL(1) grammar with
tree annotations, recursive descent plus Pratt parsing for expressions, error recovery derived
from the grammar.

The generator writes the token and node kinds, the lexer, the parser, a typed view of the syntax
tree with a visitor and a walker, and the grammar documentation. The generated code builds on the
small runtime `compiler/W5Logic.Syntax` (syntax tree, diagnostics, parser base with the error
recovery), which the project that holds the grammar must reference.

## Using it

```xml
<ItemGroup>
  <ProjectReference Include="..\W5Logic.GrammarGen\W5Logic.GrammarGen.csproj"
    OutputItemType="Analyzer" ReferenceOutputAssembly="false" />
  <CompilerVisibleItemMetadata Include="AdditionalFiles" MetadataName="GrammarNamespace" />
  <CompilerVisibleItemMetadata Include="AdditionalFiles" MetadataName="GrammarName" />
  <CompilerVisibleItemMetadata Include="AdditionalFiles" MetadataName="GrammarDiagnosticPrefix" />
  <AdditionalFiles Include="calc.grammar" GrammarNamespace="My.Calc" GrammarDiagnosticPrefix="CALC" />
  <ProjectReference Include="..\W5Logic.Syntax\W5Logic.Syntax.csproj" />
</ItemGroup>
```

`GrammarNamespace` defaults to the project's root namespace, `GrammarName` (used for the names of
the generated files) to the file name, `GrammarDiagnosticPrefix` (the prefix of the syntax error
codes) to `SYN`. The generated code is in that namespace:

- `SyntaxKind`: `None`, `EndOfFile`, `BadToken`, `Error`, every token (keywords, declared
  tokens, punctuation), then every node kind.
- `Lexer.Tokenize(text)` (all tokens including trivia, ending with `EndOfFile`),
  `Lexer.Next(text, position)`, `IsTrivia`, `IsDoc`, `IsKeyword`, `FixedText(kind)`,
  `Contextual` (contextual keyword → the token kind it is lexed as).
- `Parser.Parse(text)` → `SyntaxTree` (root node, syntax errors with codes, line map).
- A class per node kind (`LetSyntax` with `Name`, `Value`, …), an interface per rule without a node
  of its own (`IStatementSyntax`; its nodes implement it), `SyntaxNodes.Wrap(node)`,
  `SyntaxVisitor<T>` and `SyntaxWalker`.
- `GrammarDocs`: the tree shape (`Tree`), a Markdown page (`Markdown`), `Keywords`,
  `ContextualKeywords` and `Operators` (for editor highlighting).

### The syntax tree

The tree is lossless: every character of the input, trivia and bad text included, is in it
(`ToFullString()` returns the input). The immutable green tree knows only widths and can be
shared; the red tree (`SyntaxNode`, `SyntaxToken`) adds parent and position on demand. Trivia
(whitespace, comments, doc comments, unknown text) is the leading trivia of the next token.
Every child of a node carries the field (label) it belongs to; the typed classes read their
fields by that number.

### Parsing and error recovery

Recursive descent: one method per rule, decisions by a `switch` on the FIRST sets (contextual
keywords are checked by text first). A Pratt rule is a loop over its operators with binding powers
from the order of its alternatives. The parser never throws and always builds a complete tree. When
the input doesn't fit:

1. if the next token is the expected one, the current token is deleted (one "unexpected" error);
2. if the current token can follow, the expected token is inserted as missing (width 0);
3. otherwise the tokens up to the recovery set (what can follow here or in any enclosing rule) are
   skipped into an `Error` node.

Inside `*` and `+` loops a token that neither starts an item nor can follow the loop is skipped,
so one stray token doesn't end a list. After an error, the next one is reported only once the
parser consumed a real token, so one mistake gives one message; unknown text is reported by the
lexer and kept as trivia. Text nested deeper than 300 rules (or deeper than the stack allows)
is one error instead of a stack overflow: the nested part is skipped up to a closing token an
enclosing rule waits for, with brackets skipped in pairs. The recovery never deletes such a
closing token, and skipping stops at contextual keywords. Codes: `<prefix>0001` unknown text, `0002` expected, `0003` unexpected, `0004` chained
non-associative operators, `0005` nested too deep.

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
- **Lookahead:** `&item` (a token or a choice of tokens) matches when the current token is one
  of them and consumes nothing; never repeated. At the end: the last statement of a block needs
  no `;`: `Statement = value:Expr (';' | &'}');` (the error message names only the consuming
  tokens: "expected ';'"). At the start it narrows what the alternative starts with:
  `IfStatement = &('if' | 'for') value:Expr;` starts only with `if` or `for` but reads a whole
  expression. Its tokens must be able to start what follows it.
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
- **Flags** after `@` (with or without a node name): `right`, `nonassoc`, and `prefer`. `prefer`
  resolves known LL(1) conflicts on purpose and visibly; every other conflict is an error:
  - the alternative wins over the later alternatives of its rule on the tokens both can start
    with (a statement that starts with `if` over an expression statement);
  - on a Pratt operator: the operator continues the expression even when its token could also
    follow the expression (`if a { } - 1` is a subtraction, not a statement and `-1`);
  - its optional and repeated items are greedy: a token that can start the item or follow it
    enters the item (`name(…)` is a call even where a statement could start with `(`).

  A `prefer` that resolves no conflict is a warning.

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

Every problem is reported at its place in the grammar file. All codes are errors unless marked as
a warning; **with any error nothing is generated**.

**Reading the file**

| Code | Problem |
|-|-|
| GG0001 | A character that starts no token of the grammar format. |
| GG0002 | An unterminated string (`'…`) or character class (`[…`). |
| GG0003 | An invalid escape sequence in a string or character class. |
| GG0004 | A syntax error: something else was expected here. The reader skips to the next `;`. |
| GG0005 | An empty string, an empty character class, or a range whose start is after its end (`[z-a]`). |
| GG0006 | Groups nested too deep. |

**Names**

| Code | Problem |
|-|-|
| GG0100 | A name (token, rule or fragment) that is not declared. |
| GG0101 | A name or keyword declared twice, or punctuation whose generated name is already taken. |
| GG0102 | Warning: a rule that no other rule uses (except the start rule). |
| GG0103 | Warning: a token, keyword or fragment that no rule uses. |
| GG0105 | A rule with `^` (no node) that has labels, or whose alternatives name a node. |
| GG0106 | A label with two different types, or a label that doesn't stand for a token, a choice of tokens or one rule. |
| GG0107 | A word literal (`'let'`) that is not declared as `keyword` or `contextual`, or punctuation that gets no generated name. |
| GG0108 | Fragments that refer to each other in a cycle. |
| GG0109 | The grammar has no syntax rules. |
| GG0110 | A fragment used in a syntax rule, or a token used where a fragment is expected. |
| GG0111 | A trivia or doc token used in a syntax rule. |
| GG0112 | An alternative that needs a node name (`@Name`): in a rule where other alternatives name one, or with `right`/`nonassoc`. |
| GG0113 | A name the generated code can't use: a fixed token kind (`EndOfFile`, …) or a C# keyword. |
| GG0114 | The start rule creates no node of its own (`^`, or alternatives that name nodes). |
| GG0115 | More than 252 tokens: the parser's token sets hold 256 kinds. |

**LL(1) analysis**

| Code | Problem |
|-|-|
| GG0200 | Two alternatives (or two Pratt operators) that start with the same token. |
| GG0201 | A token that can start an item (optional, repeated, list item or separator, Pratt operator, alternative next to an empty one) and also follow it; the message names where the token follows. Also two alternatives that can both be empty. |
| GG0202 | Left recursion that is not the leading operand of a Pratt rule. |
| GG0203 | An optional or repeated item, a list item or a separator that can be empty. |
| GG0204 | A malformed Pratt rule: no operand alternative, an operator that can be empty, an alternative without operator, `right`/`nonassoc` on an operand, `nonassoc` on a prefix or postfix operator. |
| GG0205 | Warning: `prefer` without effect. |
| GG0206 | A misused lookahead (`&`): it doesn't stand for tokens, is repeated or optional, can never match (its tokens can't start what follows it), or stands inside a group but not at its end. |

**Tokens**

| Code | Problem |
|-|-|
| GG0300 | A token that is never produced: every text it matches is matched by a token with a higher priority. |
| GG0301 | A token that can match the empty text. |
| GG0302 | A contextual keyword that is not lexed as one token of a non-keyword kind (e.g. an identifier). |
| GG0303 | The token patterns need more than 20000 automaton states. |

**Generator**

| Code | Problem |
|-|-|
| GG0010 | The `GrammarNamespace` metadata is not a valid namespace. |
| GG9999 | An internal error of the generator (a bug): the message names the exception. |

## Tests

`compiler/W5Logic.GrammarGen.Tests`: the reader (good and broken files), name resolution, FIRST/FOLLOW
on textbook grammars and every conflict kind, the automaton (priority, longest match, non-greedy,
bad tokens, minimality, minimized vs. unminimized), the generator in a `CSharpGeneratorDriver`
(compilable output, emitted lexer = reference automaton on random inputs, diagnostics in the
grammar file, no output on errors, caching, determinism), the parser of the sample language
(tree shape, precedence, typed view, walker, one error per mistake, a mutation fuzzer, deep
nesting, a 50 000-line input), and snapshots of the generated code.

### Snapshots

`compiler/W5Logic.GrammarGen.Tests/Snapshots/*.g.cs.txt` hold the code the generator writes, so every
change of the generated code shows up as a diff in review: the lexer of the test language
(`AutomatonTest.Language`, test `GeneratorTest.LexerSnapshot`) and the parser and tree of the sample
language (`compiler/W5Logic.GrammarGen.Sample/sample.grammar`, test `GeneratorTest.SampleSnapshot`).
The tests fail when the generated code differs from the snapshot. After an intended change of the
generator, write the snapshots again and check the diff before committing:

```bash
cd compiler/W5Logic.GrammarGen.Tests
WW_GOLDEN_UPDATE=1 dotnet test --filter "FullyQualifiedName~Snapshot"   # writes the snapshots
git diff Snapshots/                                                           # review the change
dotnet test                                                                   # passes again
```

With `WW_GOLDEN_UPDATE=1` the test writes the files instead of comparing them, so it always passes;
never commit snapshots written that way without reading the diff.
