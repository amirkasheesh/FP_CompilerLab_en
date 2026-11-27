module PipeLang.Values

open PipeLang.Ast

type RuntimeError =
    | UnboundVariable of string
    | TypeError of string
    | DivisionByZero
    | FileError of path: string * message: string

type Env = Map<string, Value>

and Step =
    | Done
    | Yield of Value * (unit -> Eval<Step>)

and Value =
    | VInt of bigint
    | VStr of string
    | VBool of bool
    | VList of Value list
    | VSeq of (unit -> Eval<Step>)
    | VClosure of selfName: string option * param: string * body: Expr * env: Env
    | VBuiltin of name: string * arity: int * applied: Value list * impl: (Value list -> Eval<Value>)

and Evaluation =
    | Finished of Result<Value, RuntimeError>
    | Continue of (unit -> Evaluation)
    | Read of path: string * next: (string -> Evaluation)
    | Write of path: string * text: string * next: (unit -> Evaluation)

// A computation receives the continuation for its result. The runtime drives
// suspended steps so nested evaluation does not accumulate host stack frames.
and Eval<'a> = ('a -> Evaluation) -> Evaluation

let ok value : Eval<'a> = fun next -> Continue (fun () -> next value)
let fail err : Eval<'a> = fun _ -> Finished (Error err)

let bind (f: 'a -> Eval<'b>) (computation: Eval<'a>) : Eval<'b> =
    fun next -> Continue (fun () -> computation (fun value -> f value next))

let read path : Eval<string> = fun next -> Read (path, next)
let write path text : Eval<unit> = fun next -> Write (path, text, next)

let start (computation: Eval<Value>) =
    computation (Ok >> Finished)

type EvalBuilder() =
    member _.Return(x) = ok x
    member _.ReturnFrom(m) = m
    member _.Bind(m, f) = bind f m

let evalM = EvalBuilder()

let rec valEquals a b =
    match a, b with
    | VInt x, VInt y -> Ok (x = y)
    | VStr x, VStr y -> Ok (x = y)
    | VBool x, VBool y -> Ok (x = y)
    | VList xs, VList ys ->
        if List.length xs <> List.length ys then Ok false
        else
            List.zip xs ys
            |> List.fold (fun acc (x, y) ->
                match acc with
                | Ok true -> valEquals x y
                | other -> other) (Ok true)
    | _ -> Error (TypeError "cannot compare these values for equality")

let rec formatValue = function
    | VInt n -> n.ToString()
    | VStr s ->
        s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t")
        |> sprintf "\"%s\""
    | VBool true -> "true"
    | VBool false -> "false"
    | VList items ->
        items
        |> List.map formatValue
        |> String.concat ", "
        |> sprintf "[%s]"
    | VSeq _ -> "<seq>"
    | VClosure (Some name, _, _, _) -> sprintf "<fun %s>" name
    | VClosure (None, _, _, _) -> "<fun>"
    | VBuiltin (name, _, _, _) -> sprintf "<builtin %s>" name

let formatError = function
    | UnboundVariable name -> sprintf "Unbound variable: %s" name
    | TypeError msg -> sprintf "Type error: %s" msg
    | DivisionByZero -> "Division by zero"
    | FileError (path, msg) -> sprintf "File error (%s): %s" path msg
