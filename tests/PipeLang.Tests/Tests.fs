module PipeLang.Tests

open Xunit
open PipeLang.Parser
open PipeLang.Values
open PipeLang.Runtime

let private runPure code =
    let res, _, _ = executeMemory Map.empty code
    res

let private assertOkFormat expected code =
    match runPure code with
    | Ok v -> Assert.Equal(expected, formatValue v)
    | Error err -> Assert.Fail(sprintf "Expected Ok %s, got Error %A" expected err)

[<Fact>]
let ``Parser handles identifier starting with keyword`` () =
    assertOkFormat "3" "let letter = 3 in letter"

[<Fact>]
let ``Parser respects operator precedence and comments`` () =
    let code = """
        // comment before expression
        let p = fun x -> x == 0 in
        1 + 2 * 3 == 7 && !p 1 || false // trailing comment
    """
    assertOkFormat "true" code

[<Fact>]
let ``Parser separates division from single-line comments`` () =
    assertOkFormat "5" "10 / 2 // half of ten"

[<Fact>]
let ``Parser distinguishes subtraction from unary minus`` () =
    assertOkFormat "9" "let f = 10 in f -1"
    assertOkFormat "-2" "let f = fun x -> x * 2 in f (-1)"

[<Fact>]
let ``Parser rejects chained comparisons`` () =
    match parseProgram "1 < 2 < 3" with
    | Error _ -> ()
    | Ok ast -> Assert.Fail(sprintf "Expected parse error, got %A" ast)

[<Fact>]
let ``Parser rejects let rec on non-function`` () =
    match parseProgram "let rec x = 5 in x" with
    | Error _ -> ()
    | Ok ast -> Assert.Fail(sprintf "Expected parse error, got %A" ast)

[<Fact>]
let ``Closure preserves lexical environment`` () =
    let code = "let f = (let x = 10 in fun y -> x + y) in let x = 99 in f 1"
    assertOkFormat "11" code

[<Fact>]
let ``Currying and partial application preserve argument order`` () =
    let code = "let sub = fun x y -> x - y in let f = sub 10 in [f 3, f 8, sub 2 5]"
    assertOkFormat "[7, 2, -3]" code

[<Fact>]
let ``Recursive function works after aliasing and shadowing`` () =
    let code = """
        let rec fact = fun n -> if n == 0 then 1 else n * fact (n - 1) in
        let f = fact in
        let fact = fun n -> 0 in
        f 5
    """
    assertOkFormat "120" code

[<Fact>]
let ``Multi-argument recursive function gcd works`` () =
    let code = """
        let rec gcd a b = if b == 0 then a else gcd b (a % b) in
        gcd 48 18
    """
    assertOkFormat "6" code

[<Fact>]
let ``Short-circuit logical operators skip right operand`` () =
    assertOkFormat "false" "false && (1 / 0 == 0)"
    assertOkFormat "true" "true || (1 / 0 == 0)"

[<Fact>]
let ``Take 0 does not trigger lazy map or file IO`` () =
    let code = """["missing"] |> map readText |> take 0"""
    let res, _, log = executeMemory Map.empty code
    match res with
    | Ok v -> Assert.Equal("[]", formatValue v)
    | Error err -> Assert.Fail(sprintf "Unexpected error: %A" err)
    Assert.Empty(log)

[<Fact>]
let ``Filter and take do not force unneeded infinite tail`` () =
    let code = """
        iterate (fun n -> if n == 4 then 1 / 0 else n + 1) 1
          |> filter (fun n -> n % 2 == 0)
          |> take 2
    """
    assertOkFormat "[2, 4]" code

[<Fact>]
let ``Pipeline over infinite sequence computes sum of even squares`` () =
    let code = """
        iterate (fun n -> n + 1) 1
          |> filter (fun n -> n % 2 == 0)
          |> map (fun n -> n * n)
          |> take 3
          |> fold (fun acc x -> acc + x) 0
    """
    assertOkFormat "56" code

[<Fact>]
let ``Fold propagates division by zero error`` () =
    let code = "[2, 0] |> fold (fun acc x -> acc / x) 8"
    match runPure code with
    | Error (EvalError DivisionByZero) -> ()
    | other -> Assert.Fail(sprintf "Expected DivisionByZero, got %A" other)

[<Fact>]
let ``WriteText is visible to subsequent ReadLines in memory runtime`` () =
    let code = """if writeText "p" "a\nb\n" then readLines "p" else []"""
    let res, finalFiles, log = executeMemory Map.empty code
    match res with
    | Ok v -> Assert.Equal("""["a", "b"]""", formatValue v)
    | Error err -> Assert.Fail(sprintf "Unexpected error: %A" err)
    Assert.Equal(Some "a\nb\n", Map.tryFind "p" finalFiles)
    Assert.Equal(2, List.length log)

[<Fact>]
let ``Read error stops subsequent writeText`` () =
    let code = """writeText "out" (readText "missing")"""
    let res, finalFiles, log = executeMemory Map.empty code
    match res with
    | Error (EvalError (FileError ("missing", _))) -> ()
    | other -> Assert.Fail(sprintf "Expected FileError for missing, got %A" other)
    Assert.Equal(None, Map.tryFind "out" finalFiles)
    Assert.Equal<IoAction list>([ ReadAction "missing" ], log)

[<Fact>]
let ``Fibonacci infinite stream produces first 10 numbers`` () =
    let code = """
        iterate (fun pair -> [head (tail pair), head pair + head (tail pair)]) [0, 1]
          |> map head
          |> take 10
    """
    assertOkFormat "[0, 1, 1, 2, 3, 5, 8, 13, 21, 34]" code

[<Fact>]
let ``Text file pipeline filters and transforms log lines`` () =
    let initialFiles =
        Map.ofList [
            "log.txt", "INFO started\n  ERROR disk full  \nINFO ok\nERROR timeout\n"
        ]
    let code = """
        let errors =
            readLines "log.txt"
              |> filter (contains "ERROR")
              |> map trim
              |> join "\n"
        in
            writeText "errors.txt" errors
    """
    let res, finalFiles, _ = executeMemory initialFiles code
    match res with
    | Ok v -> Assert.Equal("true", formatValue v)
    | Error err -> Assert.Fail(sprintf "Unexpected error: %A" err)
    Assert.Equal(Some "ERROR disk full\nERROR timeout", Map.tryFind "errors.txt" finalFiles)

[<Fact>]
let ``Deep recursion uses evaluation steps instead of host stack frames`` () =
    let code = """
        let rec sum n =
            if n == 0 then 0 else n + sum (n - 1)
        in sum 100000
    """
    assertOkFormat "5000050000" code

[<Fact>]
let ``Long finite streams can be folded and filtered`` () =
    assertOkFormat "5000050000" "range 1 100000 |> fold (fun acc n -> acc + n) 0"
    assertOkFormat "[100000]" "range 1 100000 |> filter (fun n -> n == 100000) |> take 1"

[<Fact>]
let ``Lazy map executes file reads for the demanded prefix only`` () =
    let files = Map.ofList [ "a", "A"; "b", "B" ]
    let code = """["a", "b", "missing"] |> map readText |> take 2"""
    let result, finalFiles, log = executeMemory files code
    match result with
    | Ok (VList [VStr "A"; VStr "B"]) -> ()
    | other -> Assert.Fail(sprintf "Expected two file contents, got %A" other)
    Assert.Equal<Map<string, string>>(files, finalFiles)
    Assert.Equal<IoAction list>([ ReadAction "a"; ReadAction "b" ], log)

[<Fact>]
let ``ReadLines preserves empty lines and handles common line endings`` () =
    let files = Map.ofList [ "empty", ""; "blank", "\n"; "mixed", "a\r\nb\r\nc\r\r" ]
    let code = """[readLines "empty", readLines "blank", readLines "mixed"]"""
    let result, _, _ = executeMemory files code
    match result with
    | Ok (VList [VList []; VList [VStr ""]; VList [VStr "a"; VStr "b"; VStr "c"; VStr ""]]) -> ()
    | other -> Assert.Fail(sprintf "Expected lines to preserve blanks, got %A" other)

[<Fact>]
let ``Map rejects a non-function even on an empty list`` () =
    match runPure "map 1 []" with
    | Error (EvalError (TypeError _)) -> ()
    | other -> Assert.Fail(sprintf "Expected TypeError, got %A" other)

[<Fact>]
let ``Join stops at the first non-string without reading the remaining files`` () =
    let code = """
        concat [42] (map readText ["missing"]) |> join ","
    """
    let result, _, log = executeMemory Map.empty code
    match result with
    | Error (EvalError (TypeError _)) -> ()
    | other -> Assert.Fail(sprintf "Expected TypeError, got %A" other)
    Assert.Empty(log)
