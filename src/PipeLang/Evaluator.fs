module PipeLang.Evaluator

open System.Numerics
open PipeLang.Ast
open PipeLang.Values

let rec private listToStream = function
    | [] -> fun () -> ok Done
    | head :: tail -> fun () -> ok (Yield (head, listToStream tail))

let private toStream = function
    | VList items -> Ok (listToStream items)
    | VSeq stream -> Ok stream
    | _ -> Error (TypeError "expected a list or sequence")

let private splitLines (text: string) =
    if text = "" then []
    else
        let lines = text.Split([| "\r\n"; "\r"; "\n" |], System.StringSplitOptions.None)
        let count =
            if lines.[lines.Length - 1] = "" then lines.Length - 1
            else lines.Length
        List.init count (fun index -> lines.[index])

let rec eval (env: Env) (expr: Expr) : Eval<Value> =
    match expr with
    | IntLit n -> ok (VInt n)
    | StrLit s -> ok (VStr s)
    | BoolLit b -> ok (VBool b)
    | Var name ->
        match Map.tryFind name env with
        | Some v -> ok v
        | None -> fail (UnboundVariable name)
    | ListLit items ->
        let rec evalItems acc = function
            | [] -> ok (VList (List.rev acc))
            | e :: rest ->
                evalM {
                    let! v = eval env e
                    return! evalItems (v :: acc) rest
                }
        evalItems [] items
    | Lambda (param, body) ->
        ok (VClosure (None, param, body, env))
    | Let (false, name, valueExpr, bodyExpr) ->
        evalM {
            let! value = eval env valueExpr
            return! eval (Map.add name value env) bodyExpr
        }
    | Let (true, name, Lambda (param, fnBody), bodyExpr) ->
        let closure = VClosure (Some name, param, fnBody, env)
        eval (Map.add name closure env) bodyExpr
    | Let (true, _, _, _) ->
        fail (TypeError "let rec expects a function")
    | If (condExpr, thenExpr, elseExpr) ->
        evalM {
            let! condVal = eval env condExpr
            match condVal with
            | VBool true -> return! eval env thenExpr
            | VBool false -> return! eval env elseExpr
            | _ -> return! fail (TypeError "if condition must be a boolean")
        }
    | Apply (fnExpr, argExpr) ->
        evalM {
            let! fnVal = eval env fnExpr
            let! argVal = eval env argExpr
            return! apply fnVal argVal
        }
    | Unary (op, inner) ->
        evalM {
            let! v = eval env inner
            match op, v with
            | Neg, VInt n -> return VInt (-n)
            | Not, VBool b -> return VBool (not b)
            | Neg, _ -> return! fail (TypeError "unary '-' expects an integer")
            | Not, _ -> return! fail (TypeError "unary '!' expects a boolean")
        }
    | Binary (And, left, right) ->
        evalM {
            let! lv = eval env left
            match lv with
            | VBool false -> return VBool false
            | VBool true ->
                let! rv = eval env right
                match rv with
                | VBool b -> return VBool b
                | _ -> return! fail (TypeError "'&&' expects booleans")
            | _ -> return! fail (TypeError "'&&' expects booleans")
        }
    | Binary (Or, left, right) ->
        evalM {
            let! lv = eval env left
            match lv with
            | VBool true -> return VBool true
            | VBool false ->
                let! rv = eval env right
                match rv with
                | VBool b -> return VBool b
                | _ -> return! fail (TypeError "'||' expects booleans")
            | _ -> return! fail (TypeError "'||' expects booleans")
        }
    | Binary (op, left, right) ->
        evalM {
            let! lv = eval env left
            let! rv = eval env right
            return! evalBinary op lv rv
        }

and evalBinary op lv rv =
    match op, lv, rv with
    | Add, VInt a, VInt b -> ok (VInt (a + b))
    | Add, VStr a, VStr b -> ok (VStr (a + b))
    | Sub, VInt a, VInt b -> ok (VInt (a - b))
    | Mul, VInt a, VInt b -> ok (VInt (a * b))
    | Div, VInt _, VInt b when b = 0I -> fail DivisionByZero
    | Div, VInt a, VInt b -> ok (VInt (a / b))
    | Mod, VInt _, VInt b when b = 0I -> fail DivisionByZero
    | Mod, VInt a, VInt b -> ok (VInt (a % b))
    | Eq, a, b ->
        match valEquals a b with
        | Ok eq -> ok (VBool eq)
        | Error err -> fail err
    | Ne, a, b ->
        match valEquals a b with
        | Ok eq -> ok (VBool (not eq))
        | Error err -> fail err
    | Lt, VInt a, VInt b -> ok (VBool (a < b))
    | Le, VInt a, VInt b -> ok (VBool (a <= b))
    | Gt, VInt a, VInt b -> ok (VBool (a > b))
    | Ge, VInt a, VInt b -> ok (VBool (a >= b))
    | Lt, VStr a, VStr b -> ok (VBool (a < b))
    | Le, VStr a, VStr b -> ok (VBool (a <= b))
    | Gt, VStr a, VStr b -> ok (VBool (a > b))
    | Ge, VStr a, VStr b -> ok (VBool (a >= b))
    | _ -> fail (TypeError "invalid operand types for binary operator")

and apply (fnVal: Value) (argVal: Value) : Eval<Value> =
    match fnVal with
    | VClosure (selfName, param, body, captured) ->
        let baseEnv =
            match selfName with
            | None -> captured
            | Some name -> Map.add name fnVal captured
        let callEnv = Map.add param argVal baseEnv
        eval callEnv body
    | VBuiltin (name, arity, applied, impl) ->
        let nextApplied = applied @ [ argVal ]
        if List.length nextApplied < arity then
            ok (VBuiltin (name, arity, nextApplied, impl))
        else
            impl nextApplied
    | _ -> fail (TypeError "attempted to call a non-function value")

let private builtin name arity impl =
    name, VBuiltin (name, arity, [], impl)

let rec private iterateStream f current : unit -> Eval<Step> =
    fun () ->
        ok (Yield (current, fun () ->
            evalM {
                let! nextVal = apply f current
                return! iterateStream f nextVal ()
            }))

let rec private rangeStream current stop : unit -> Eval<Step> =
    fun () ->
        if current > stop then ok Done
        else ok (Yield (VInt current, rangeStream (current + 1I) stop))

let rec private mapStream f stream : unit -> Eval<Step> =
    fun () ->
        evalM {
            let! step = stream ()
            match step with
            | Done -> return Done
            | Yield (v, rest) ->
                let! mapped = apply f v
                return Yield (mapped, mapStream f rest)
        }

let rec private filterStream p stream : unit -> Eval<Step> =
    fun () ->
        let rec findNext s =
            evalM {
                let! step = s ()
                match step with
                | Done -> return Done
                | Yield (v, rest) ->
                    let! keep = apply p v
                    match keep with
                    | VBool true -> return Yield (v, filterStream p rest)
                    | VBool false -> return! findNext rest
                    | _ -> return! fail (TypeError "filter predicate must return a boolean")
            }
        findNext stream

let private takeFromStream count stream =
    let rec loop remaining acc s =
        if remaining <= 0I then
            ok (VList (List.rev acc))
        else
            evalM {
                let! step = s ()
                match step with
                | Done -> return VList (List.rev acc)
                | Yield (v, rest) -> return! loop (remaining - 1I) (v :: acc) rest
            }
    loop count [] stream

let private dropStream count stream : unit -> Eval<Step> =
    fun () ->
        let rec skip remaining s =
            if remaining <= 0I then s ()
            else
                evalM {
                    let! step = s ()
                    match step with
                    | Done -> return Done
                    | Yield (_, rest) -> return! skip (remaining - 1I) rest
                }
        skip count stream

let private foldStream f initial stream =
    let rec loop acc s =
        evalM {
            let! step = s ()
            match step with
            | Done -> return acc
            | Yield (v, rest) ->
                let! partial = apply f acc
                let! nextAcc = apply partial v
                return! loop nextAcc rest
        }
    loop initial stream

let private collectStream convert stream =
    let rec loop acc s =
        evalM {
            let! step = s ()
            match step with
            | Done -> return List.rev acc
            | Yield (value, rest) ->
                let! item = convert value
                return! loop (item :: acc) rest
        }
    loop [] stream

let rec private zipStreams s1 s2 : unit -> Eval<Step> =
    fun () ->
        evalM {
            let! step1 = s1 ()
            match step1 with
            | Done -> return Done
            | Yield (v1, rest1) ->
                let! step2 = s2 ()
                match step2 with
                | Done -> return Done
                | Yield (v2, rest2) ->
                    return Yield (VList [ v1; v2 ], zipStreams rest1 rest2)
        }

let rec private concatStreams s1 s2 : unit -> Eval<Step> =
    fun () ->
        evalM {
            let! step1 = s1 ()
            match step1 with
            | Done -> return! s2 ()
            | Yield (v1, rest1) -> return Yield (v1, concatStreams rest1 s2)
        }

let initialEnv : Env =
    Map.ofList [
        builtin "iterate" 2 (function
            | [ (VClosure _ | VBuiltin _) as f; seed ] -> ok (VSeq (iterateStream f seed))
            | _ -> fail (TypeError "iterate expects a function and an initial value"))

        builtin "range" 2 (function
            | [ VInt a; VInt b ] -> ok (VSeq (rangeStream a b))
            | _ -> fail (TypeError "range expects two integers"))

        builtin "map" 2 (function
            | [ (VClosure _ | VBuiltin _) as f; xs ] ->
                match toStream xs with
                | Ok s -> ok (VSeq (mapStream f s))
                | Error e -> fail e
            | _ -> fail (TypeError "map expects a function and a sequence"))

        builtin "filter" 2 (function
            | [ (VClosure _ | VBuiltin _) as p; xs ] ->
                match toStream xs with
                | Ok s -> ok (VSeq (filterStream p s))
                | Error e -> fail e
            | _ -> fail (TypeError "filter expects a predicate and a sequence"))

        builtin "take" 2 (function
            | [ VInt n; xs ] ->
                match toStream xs with
                | Ok s -> takeFromStream n s
                | Error e -> fail e
            | _ -> fail (TypeError "take expects an integer and a sequence"))

        builtin "drop" 2 (function
            | [ VInt n; xs ] ->
                match toStream xs with
                | Ok s -> ok (VSeq (dropStream n s))
                | Error e -> fail e
            | _ -> fail (TypeError "drop expects an integer and a sequence"))

        builtin "fold" 3 (function
            | [ (VClosure _ | VBuiltin _) as f; init; xs ] ->
                match toStream xs with
                | Ok s -> foldStream f init s
                | Error e -> fail e
            | _ -> fail (TypeError "fold expects a function, initial value, and sequence"))

        builtin "toList" 1 (function
            | [ VList items ] -> ok (VList items)
            | [ VSeq s ] -> collectStream ok s |> bind (VList >> ok)
            | _ -> fail (TypeError "toList expects a list or sequence"))

        builtin "head" 1 (function
            | [ xs ] ->
                match toStream xs with
                | Ok s ->
                    evalM {
                        let! step = s ()
                        match step with
                        | Done -> return! fail (TypeError "head called on empty sequence")
                        | Yield (v, _) -> return v
                    }
                | Error e -> fail e
            | _ -> fail (TypeError "head expects a list or sequence"))

        builtin "tail" 1 (function
            | [ xs ] ->
                match toStream xs with
                | Ok s ->
                    evalM {
                        let! step = s ()
                        match step with
                        | Done -> return! fail (TypeError "tail called on empty sequence")
                        | Yield (_, rest) -> return VSeq rest
                    }
                | Error e -> fail e
            | _ -> fail (TypeError "tail expects a list or sequence"))

        builtin "cons" 2 (function
            | [ x; VList items ] -> ok (VList (x :: items))
            | [ x; VSeq s ] -> ok (VSeq (fun () -> ok (Yield (x, s))))
            | _ -> fail (TypeError "cons expects a value and a list or sequence"))

        builtin "isEmpty" 1 (function
            | [ xs ] ->
                match toStream xs with
                | Ok s ->
                    evalM {
                        let! step = s ()
                        match step with
                        | Done -> return VBool true
                        | Yield _ -> return VBool false
                    }
                | Error e -> fail e
            | _ -> fail (TypeError "isEmpty expects a list or sequence"))

        builtin "length" 1 (function
            | [ VList items ] -> ok (VInt (bigint (List.length items)))
            | [ VSeq s ] ->
                let rec count acc stream =
                    evalM {
                        let! step = stream ()
                        match step with
                        | Done -> return VInt acc
                        | Yield (_, rest) -> return! count (acc + 1I) rest
                    }
                count 0I s
            | _ -> fail (TypeError "length expects a list or sequence"))

        builtin "zip" 2 (function
            | [ xs; ys ] ->
                match toStream xs, toStream ys with
                | Ok s1, Ok s2 -> ok (VSeq (zipStreams s1 s2))
                | Error e, _ | _, Error e -> fail e
            | _ -> fail (TypeError "zip expects two lists or sequences"))

        builtin "concat" 2 (function
            | [ xs; ys ] ->
                match toStream xs, toStream ys with
                | Ok s1, Ok s2 -> ok (VSeq (concatStreams s1 s2))
                | Error e, _ | _, Error e -> fail e
            | _ -> fail (TypeError "concat expects two lists or sequences"))

        builtin "split" 2 (function
            | [ VStr sep; VStr text ] ->
                let parts =
                    text.Split([| sep |], System.StringSplitOptions.None)
                    |> Array.toList
                    |> List.map VStr
                ok (VList parts)
            | _ -> fail (TypeError "split expects two strings"))

        builtin "join" 2 (function
            | [ VStr sep; xs ] ->
                match toStream xs with
                | Error e -> fail e
                | Ok s ->
                    let asString = function
                        | VStr text -> ok text
                        | _ -> fail (TypeError "join expects a sequence of strings")
                    evalM {
                        let! parts = collectStream asString s
                        return VStr (String.concat sep parts)
                    }
            | _ -> fail (TypeError "join expects a separator string and a sequence"))

        builtin "strLen" 1 (function
            | [ VStr s ] -> ok (VInt (bigint s.Length))
            | _ -> fail (TypeError "strLen expects a string"))

        builtin "contains" 2 (function
            | [ VStr sub; VStr text ] -> ok (VBool (text.Contains(sub)))
            | _ -> fail (TypeError "contains expects two strings"))

        builtin "trim" 1 (function
            | [ VStr s ] -> ok (VStr (s.Trim()))
            | _ -> fail (TypeError "trim expects a string"))

        builtin "toUpper" 1 (function
            | [ VStr s ] -> ok (VStr (s.ToUpperInvariant()))
            | _ -> fail (TypeError "toUpper expects a string"))

        builtin "toLower" 1 (function
            | [ VStr s ] -> ok (VStr (s.ToLowerInvariant()))
            | _ -> fail (TypeError "toLower expects a string"))

        builtin "toString" 1 (function
            | [ VStr s ] -> ok (VStr s)
            | [ v ] -> ok (VStr (formatValue v))
            | _ -> fail (TypeError "toString expects 1 argument"))

        builtin "toInt" 1 (function
            | [ VStr s ] ->
                match BigInteger.TryParse(s.Trim()) with
                | true, n -> ok (VInt n)
                | false, _ -> fail (TypeError (sprintf "cannot parse '%s' as integer" s))
            | _ -> fail (TypeError "toInt expects a string"))

        builtin "readText" 1 (function
            | [ VStr path ] -> read path |> bind (VStr >> ok)
            | _ -> fail (TypeError "readText expects a file path string"))

        builtin "readLines" 1 (function
            | [ VStr path ] ->
                read path |> bind (splitLines >> List.map VStr >> VList >> ok)
            | _ -> fail (TypeError "readLines expects a file path string"))

        builtin "writeText" 2 (function
            | [ VStr path; VStr text ] -> write path text |> bind (fun () -> ok (VBool true))
            | _ -> fail (TypeError "writeText expects a path string and content string"))
    ]

let evalProgram expr = eval initialEnv expr
