module PipeLang.Program

open System
open PipeLang.Values
open PipeLang.Runtime

let private printResult = function
    | Ok value ->
        printfn "%s" (formatValue value)
        0
    | Error (ParseError msg) ->
        eprintfn "Parse error:\n%s" msg
        1
    | Error (EvalError err) ->
        eprintfn "Runtime error: %s" (formatError err)
        1

let rec private repl () =
    printf "pipe> "
    match Console.ReadLine() with
    | null -> 0
    | line when line.Trim() = ":q" || line.Trim() = ":quit" -> 0
    | line when String.IsNullOrWhiteSpace(line) -> repl ()
    | line ->
        executeDisk line |> printResult |> ignore
        repl ()

[<EntryPoint>]
let main argv =
    match argv with
    | [| "-e"; code |] ->
        executeDisk code |> printResult
    | [| filePath |] when filePath <> "-e" ->
        match readSourceFile filePath with
        | Ok source -> executeDisk source |> printResult
        | Error err ->
            eprintfn "%s" (formatError err)
            1
    | [||] ->
        printfn "Pipe REPL (:q to exit)"
        repl ()
    | _ ->
        eprintfn "Usage: PipeLang [<file.pipe> | -e \"<expr>\"]"
        1
