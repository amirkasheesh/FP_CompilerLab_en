# AI Usage Log (PipeLang)

This document records the exact prompts, key response takeaways, manual architectural adjustments, test suite development, and verification steps used while building **Pipe**.

---

## Step 1 — Language Concept & EBNF Grammar (Stage 1)

**Prompt 1:**
> Придумай название и простой синтаксис для небольшого функционального языка программирования на основе лямбда-исчисления с конвейерной обработкой данных через оператор |> и ленивыми бесконечными последовательностями. В языке должны быть: let и let rec для переменных и рекурсивных функций; анонимные функции с каррированием, частичным применением и замыканиями; условие if then else; списки и ленивые последовательности с map, filter, take и fold; базовая арифметика, сравнения, строки и булевы значения; простые встроенные функции для чтения и записи текстовых файлов. Синтаксис должен быть максимально простым и однозначным для парсинга через FParsec без чувствительности к отступам и без системы типов. Дай 3 коротких варианта названия языка, компактную грамматику в EBNF и два примера кода - вычисление факториала и конвейер над бесконечной последовательностью.

**Key Output Taken:**
- Selected the name **Pipe** (from Pipe / Stream / Flow).
- Adopted `let [rec] name = expr in expr` to avoid indentation sensitivity.
- Adopted single-argument desugaring: `fun x y -> body` becomes nested lambdas, `f a b` becomes `(f a) b`, and `x |> f` becomes `f x`.
- Baseline examples: recursive factorial and infinite even-squares pipeline (`iterate |> filter |> map |> take |> fold`).

**Manual Refinements Applied:**
- Extended the grammar with boolean logic operators (`&&`, `||`, `!`) and `//` single-line comments so larger examples remain expressive.
- Added syntactic sugar `let [rec] f x y = ... in ...` alongside `let [rec] f = fun x y -> ... in ...`.

---

## Step 2 — AST & FParsec Parser Design (Stage 1)

**Prompt 2:**
> На основе выбранной грамматики языка Pipe опиши на F# типы AST через Discriminated Unions и структуру парсера на FParsec. Добавь к грамматике логические операторы &&, ||, ! и однострочные комментарии //. Покажи как в FParsec аккуратно разделить ключевые слова и идентификаторы вроде letter; как разобрать левоассоциативное применение функций f a b; как настроить приоритеты операторов |>, ||, &&, сравнений и арифметики; как десахаризовать fun x y -> body в вложенные лямбды. Код должен быть компактным, чисто функциональным и без лишнего усложнения.

**Key Output Taken:**
- Compact AST with `UnaryOp`, `BinaryOp`, and `Expr` (`IntLit of bigint`, `StrLit`, `BoolLit`, `ListLit`, `Var`, `Lambda`, `Apply`, `Let`, `If`, `Unary`, `Binary`).
- Keyword boundary handling via `attempt (skipString s .>> notFollowedBy (satisfy isNameChar))`.
- Pure recursive parser tie-off using `Lazy<Parser<Expr, unit>>` instead of `createParserForwardedToRef`.

**Manual Refinements Applied:**
1. **Prefix Lookahead Tightening:** Added explicit `attempt (... .>> notFollowedBy ...)` checks for unary `!` (not `!=`) and `-` (not `->`) inside `lexeme`, while keeping `attempt` on `sym` and `//` comments for uniform backtracking clarity alongside FParsec's atomic `skipString`.
2. **String Escapes & Function Binding Sugar:** Added `\r` and `\t` escape support in string literals and parameter list sugar in `let [rec]` headers.
3. **Module Separation:** Split `Ast.fs` and `Parser.fs` into dedicated modules for clarity.

---

## Step 3 — Pure `let rec` and Lazy Sequences Architecture (Stage 2)

**Prompt 3:**
> Делаю небольшой eval-apply интерпретатор на F# без mutable и ref. Подскажи два конкретных архитектурных приёма: как чище всего реализовать рекурсию let rec в окружении Map без изменяемых ссылок; как представить ленивую бесконечную последовательность в типе Value, чтобы она дружила с обычными списками и функциями map, filter, take и fold. Нужны короткие идеи и сравнение плюсов и минусов, без написания всего интерпретатора целиком.

**Key Output Taken:**
- Store `selfName: string option` directly inside `VClosure`; re-bind `name -> closure` in `apply` before binding the parameter (preserving lexical scope, aliasing, and parameter shadowing).
- Represent lazy sequences via `VSeq of (unit -> Eval<Step>)` with `Step = Done | Yield of Value * (unit -> Eval<Step>)`, and adapt `VList` to the same stream protocol.

**Manual Implementation Decisions:**
- Verified that `selfName` closures naturally support multi-argument recursive functions (such as `gcd a b`) because the outer `selfName` binding is captured in the environment of inner curried lambdas.
- Added explicit `valEquals` in `Values.fs` because `Value` contains function payloads (`VSeq`, `VBuiltin`) and therefore does not support F# structural equality.
- Expanded the standard library with `range`, `drop`, `toList`, `head`, `tail`, `cons`, `isEmpty`, `length`, `zip`, `concat`, and string helpers (`split`, `join`, `strLen`, `contains`, `trim`, `toUpper`, `toLower`, `toString`, `toInt`) while keeping every function curried via `VBuiltin`.

---

## Step 4 — Pure I/O Separation & Test Suite Design (Stages 2–3)

**Prompt 4:**
> Для этого же интерпретатора Pipe на F# подскажи две вещи без написания полного кода: как в функциональном стиле аккуратно отделить файловые функции readText, readLines и writeText от чистого ядра eval-apply, чтобы их было легко тестировать без реального диска; какие 6-8 самых важных и хитрых тест-кейсов стоит обязательно проверить в тест-сьюте для проверки ленивости, замыканий, рекурсии, каррирования и обработки ошибок.

**Key Output Taken:**
- Algebraic effect model separating pure evaluation from side effects, with two separate runners: `runDisk` (real `System.IO`) and `runMemory` (immutable `Map<string, string>` plus an `IoAction list` trace log).
- 8 core behavioral test scenarios covering closures, currying order, recursive shadowing, zero-demand laziness (`take 0` with `readText`), infinite tail non-evaluation (`1 / 0`), `fold` error propagation, write-then-read visibility, and read-error short-circuiting.

**How the Test Suite Was Developed:**
- Because automated unit testing with **xUnit** in F# was not covered in the course syllabus, ChatGPT was used to scaffold the `PipeLang.Tests` xUnit project configuration (`PipeLang.Tests.fsproj`) and generate a substantial part of the xUnit test cases in `tests/PipeLang.Tests/Tests.fs` (starting from the 8 behavioral scenarios above and expanding to parser edge cases, short-circuit logic, streams, and error handling).
- Every generated test was reviewed manually and verified locally by compiling and executing all test methods against the interpreter on .NET 8.

---

## Step 5 — Verification, Stress-Testing & Refinement (Stage 3)

After building the project on .NET 8, running all 5 `.pipe` examples, and reviewing edge cases with AI assistance, several improvements were applied and verified with additional tests:

1. **Stack-Safe Trampoline (`Values.fs`, `Runtime.fs`):** Deep recursion and long sequences (e.g., `range 1 100000 |> length` or long chains of file reads) could overflow the host stack when chaining recursive calls directly or inside `try` blocks. Refactored `Eval<'a>` to continuation-passing style returning `Evaluation` (`Finished | Continue | Read | Write`) driven by tail-recursive loops in `runDisk` and `runMemory`, with `fileOperation` isolating exception handling outside the loop.
2. **`readLines` Edge Cases (`Evaluator.fs`):** Fixed `splitLines` so an empty file returns `[]`, a single newline (`"\n"`) returns `[""]`, and `\r\n`, `\r`, and `\n` line endings are handled consistently.
3. **Strict Error & Laziness Guarantees (`Evaluator.fs`):** Ensured `map` validates that its first argument is callable even on empty lists, and `join` stops at the first non-string element without forcing subsequent lazy file reads.
4. **Expanded Test Coverage & Documentation (`Tests.fs`, `README.md`):** Expanded `tests/PipeLang.Tests/Tests.fs` to **25 xUnit `[<Fact>]` tests** (adding regression tests for deep recursion, long finite streams, lazy prefix file reads, `readLines` empty lines, `map` type validation, and `join` early termination), and updated `README.md` side-by-side so the documentation matches the final implementation.
