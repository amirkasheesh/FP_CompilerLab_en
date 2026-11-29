# Pipe

Pipe is a small functional language for writing data pipelines. Its interpreter is written in F# and uses FParsec to parse Pipe source code.

link to demo video: https://disk.360.yandex.ru/d/JvAV38jwrPITJA

## Project Statement

A Pipe expression can generate an infinite sequence, pass it through several transformations, and pull just enough elements to produce a finite answer. For example, the even-squares program starts with all positive integers and computes the sum of the first ten even squares. Each operation appears in the order the data flows through it.

The part I chose to emphasize is how a few language rules support the whole pipeline. The parser turns `xs |> map f` into `map f xs`. Functions take one argument at a time, so `map f` is an ordinary partially applied function. The same application rule handles user-defined functions and library operations. Lists and lazy sequences share the sequence operations, so a pipeline can start with a list, an infinite generator, or lines from a file.

## Run the project

Install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Run these commands from the repository root.

```sh
dotnet build
dotnet test --no-build
dotnet run --no-build --project src/PipeLang -- examples/01_factorial.pipe
```

Pass `-e` and an expression for a quick check. Run the project with no arguments to open the single-line REPL. Enter `:q` to exit.

```sh
dotnet run --no-build --project src/PipeLang -- -e 'range 1 5 |> map (fun n -> n * n) |> take 3'
```

Expected output is `[1, 4, 9]`.

## Language guide

A program is one expression. A binding has the form `let name = value in body`. Functions use `fun x -> body`, and function application uses spaces. `fun x y -> body` is shorthand for nested lambdas, and `f x y` applies the arguments from left to right. `let rec f x = body in expression` defines a recursive function. Conditionals use `if condition then a else b`.

```text
let add x y = x + y in
let addTen = add 10 in
[1, 2, 3] |> map addTen |> take 3
```

The result is `[11, 12, 13]`. `addTen` is a closure that retains the value of `x` after the first argument to `add` is supplied.

- Values include arbitrary-precision integers, strings, booleans, lists, sequences, and functions. Operand types are checked during evaluation.
- Application binds tighter than prefix `-` and `!`. The remaining operators, from tightest to loosest, are multiplication/division/remainder, addition/subtraction, comparison, `&&`, `||`, and the pipeline.
- `+` also concatenates strings. Comparisons use `==`, `!=`, `<`, `<=`, `>`, and `>=`. Use parentheses for a negative argument, as in `f (-1)`.
- Whitespace between tokens is flexible, and `//` starts a line comment. Strings are double-quoted and lists use comma-separated elements in brackets.
- Ordinary function arguments are evaluated eagerly. Lazy sequence operations request elements on demand. `if`, `&&`, and `||` skip branches that are unnecessary.

### Implemented features

- [x] Named variables with `let`
- [x] Recursion with `let rec`
- [x] Lazy evaluation for sequences
- [x] Functions, currying, and partial application
- [x] Lexically scoped closures
- [x] File input and output with `readText`, `readLines`, and `writeText`
- [x] Lists and lazy sequences
- [x] Library functions for lists and sequences

### Standard library

| Purpose | Functions |
| --- | --- |
| Generate sequences | `iterate f seed` emits the seed followed by successive applications of `f`. `range start stop` includes both endpoints when `start <= stop`. |
| Transform sequences | `map f xs`, `filter predicate xs`, `drop n xs`, `zip xs ys`, `concat xs ys`, `cons x xs`, `tail xs` |
| Consume sequences | `take n xs` returns up to `n` elements as a list. `fold f initial xs`, `toList xs`, and `length xs` consume the entire input. `head xs` and `isEmpty xs` inspect the first step. |
| Work with strings | `split separator text`, `join separator xs`, `strLen text`, `contains substring text`, `trim text`, `toUpper text`, `toLower text`, `toString value`, `toInt text` |
| Work with files | `readText path` returns the file contents, `readLines path` returns a list of lines, and `writeText path text` writes the text and returns `true` on success. Relative paths are resolved from the working directory. |

Use `take` before consuming an entire infinite sequence. Evaluating a sequence directly prints `<seq>`.

## Examples

Run any file in the table with `dotnet run --no-build --project src/PipeLang -- examples/<filename>`.

| Program | What it shows | Expected result |
| --- | --- | --- |
| [01_factorial.pipe](examples/01_factorial.pipe) | Recursive functions, branches, and a list of results | `[1, 120, 3628800, 2432902008176640000]` |
| [02_infinite_pipeline.pipe](examples/02_infinite_pipeline.pipe) | Filtering and mapping an infinite sequence, taking ten elements, and folding them | `1540` |
| [03_fibonacci_stream.pipe](examples/03_fibonacci_stream.pipe) | Generating Fibonacci numbers from a pair of successive values | `[0, 1, 1, 2, 3, 5, 8, 13, 21, 34, 55, 89, 144, 233, 377]` |
| [04_primes_stream.pipe](examples/04_primes_stream.pipe) | Using a recursive predicate to filter an infinite sequence | `[2, 3, 5, 7, 11, 13, 17, 19, 23, 29, 31, 37, 41, 43, 47]` |
| [05_file_processing.pipe](examples/05_file_processing.pipe) | Reading a log, selecting error lines, normalizing them, and writing a report | Two error lines printed and saved to `examples/errors_out.txt` |

## Implementation

1. [Parser.fs](src/PipeLang/Parser.fs) uses FParsec to construct the [AST](src/PipeLang/Ast.fs). The parser lowers pipelines and multi-argument syntax to application and single-argument lambdas.
2. [Evaluator.fs](src/PipeLang/Evaluator.fs) evaluates expressions in immutable `Map` environments. A recursive closure records its own name and rebinds itself when called. Lazy streams yield one value at a time and provide a continuation for the next element.
3. [Values.fs](src/PipeLang/Values.fs) defines runtime values and suspended evaluation steps. [Runtime.fs](src/PipeLang/Runtime.fs) drives those steps and handles read and write requests on disk or against an in-memory file map.

The [25 xUnit tests](tests/PipeLang.Tests/Tests.fs) cover parsing, scope and closures, currying, deep recursion, lazy evaluation, runtime errors, and the order of file operations.

## Author and AI use

Amir Bagdatov is the sole student author. The project was completed individually. [AI_USAGE.md](AI_USAGE.md) records prompts, generated contributions, and verification.
