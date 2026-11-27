module PipeLang.Runtime

open System.IO
open PipeLang.Parser
open PipeLang.Values
open PipeLang.Evaluator

type IoAction =
    | ReadAction of path: string
    | WriteAction of path: string * text: string

type ProgramError =
    | ParseError of string
    | EvalError of RuntimeError

let private fileOperation path operation =
    try Ok (operation ())
    with
    | :? IOException
    | :? System.UnauthorizedAccessException
    | :? System.ArgumentException
    | :? System.NotSupportedException as ex -> Error (FileError (path, ex.Message))

let readSourceFile path =
    fileOperation path (fun () -> File.ReadAllText(path))

let runDisk computation =
    let rec loop = function
        | Finished res -> res
        | Continue next -> loop (next ())
        | Read (path, next) ->
            match readSourceFile path with
            | Ok text -> loop (next text)
            | Error err -> Error err
        | Write (path, text, next) ->
            match fileOperation path (fun () -> File.WriteAllText(path, text)) with
            | Ok () -> loop (next ())
            | Error err -> Error err
    loop (start computation)

let runMemory (initialFiles: Map<string, string>) computation =
    let rec loop files log comp =
        match comp with
        | Finished res -> res, files, List.rev log
        | Continue next -> loop files log (next ())
        | Read (path, next) ->
            let nextLog = ReadAction path :: log
            match Map.tryFind path files with
            | Some text -> loop files nextLog (next text)
            | None -> Error (FileError (path, "File not found")), files, List.rev nextLog
        | Write (path, text, next) ->
            let nextLog = WriteAction (path, text) :: log
            let nextFiles = Map.add path text files
            loop nextFiles nextLog (next ())
    loop initialFiles [] (start computation)

let executeDisk source =
    match parseProgram source with
    | Error msg -> Error (ParseError msg)
    | Ok expr ->
        match runDisk (evalProgram expr) with
        | Ok value -> Ok value
        | Error err -> Error (EvalError err)

let executeMemory files source =
    match parseProgram source with
    | Error msg -> Error (ParseError msg), files, []
    | Ok expr ->
        let res, finalFiles, log = runMemory files (evalProgram expr)
        match res with
        | Ok value -> Ok value, finalFiles, log
        | Error err -> Error (EvalError err), finalFiles, log
