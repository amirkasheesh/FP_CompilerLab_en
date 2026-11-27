module PipeLang.Parser

open System.Numerics
open FParsec
open PipeLang.Ast

type private P<'a> = Parser<'a, unit>

let private trivia : P<unit> =
    let comment = attempt (skipString "//") >>. skipRestOfLine true
    skipMany (spaces1 <|> comment)

let private lexeme p = p .>> trivia
let private sym s = lexeme (attempt (skipString s))

let private reserved =
    set [ "let"; "rec"; "in"; "fun"; "if"; "then"; "else"; "true"; "false" ]

let private isNameChar c = isAsciiLetter c || isDigit c || c = '_'

let private kw s =
    lexeme (attempt (skipString s .>> notFollowedBy (satisfy isNameChar)))

let private name : P<string> =
    let word = many1Satisfy2 isAsciiLetter isNameChar
    let check s =
        if Set.contains s reserved then fail "expected an identifier"
        else preturn s
    lexeme (attempt (word >>= check))

let private integer : P<Expr> =
    lexeme (many1Satisfy isDigit)
    |>> fun s -> IntLit (BigInteger.Parse(s))

let private stringLiteral : P<Expr> =
    let escaped =
        pchar '\\' >>. choice [
            pchar '"'
            pchar '\\'
            pchar 'n' >>% '\n'
            pchar 'r' >>% '\r'
            pchar 't' >>% '\t'
        ]
    let content = manyChars (noneOf "\"\\\r\n" <|> escaped)
    lexeme (between (pchar '"') (pchar '"') content) |>> StrLit

let private buildExpr (expr: P<Expr>) : P<Expr> =
    let atom =
        choice [
            integer
            stringLiteral
            kw "true" >>% BoolLit true
            kw "false" >>% BoolLit false
            name |>> Var
            between (sym "(") (sym ")") expr
            between (sym "[") (sym "]") (sepBy expr (sym ",")) |>> ListLit
        ]

    let apply f x = Apply (f, x)
    let application = pipe2 atom (many atom) (List.fold apply)

    let prefix =
        choice [
            lexeme (attempt (skipChar '!' .>> notFollowedBy (pchar '='))) >>% Not
            lexeme (attempt (skipChar '-' .>> notFollowedBy (pchar '>'))) >>% Neg
        ]

    let unary =
        pipe2 (many prefix) application (fun ops body ->
            List.foldBack (fun op e -> Unary (op, e)) ops body)

    let operators entries =
        entries
        |> List.map (fun (token, op) ->
            sym token >>% (fun left right -> Binary (op, left, right)))
        |> choice

    let product = chainl1 unary (operators [ "*", Mul; "/", Div; "%", Mod ])
    let sum = chainl1 product (operators [ "+", Add; "-", Sub ])

    let cmp =
        operators [
            "==", Eq
            "!=", Ne
            "<=", Le
            ">=", Ge
            "<", Lt
            ">", Gt
        ]

    let comparison =
        pipe2 sum (opt (cmp .>>. sum)) (fun left tail ->
            match tail with
            | None -> left
            | Some (op, right) -> op left right)

    let conjunction = chainl1 comparison (operators [ "&&", And ])
    let disjunction = chainl1 conjunction (operators [ "||", Or ])
    let pipeline = chainl1 disjunction (sym "|>" >>% (fun x f -> Apply (f, x)))

    let lambda =
        pipe2 (kw "fun" >>. many1 name .>> sym "->") expr (fun args body ->
            List.foldBack (fun arg inner -> Lambda (arg, inner)) args body)

    let conditional =
        pipe3 (kw "if" >>. expr) (kw "then" >>. expr) (kw "else" >>. expr)
            (fun cond yes no -> If (cond, yes, no))

    let binding =
        let header = kw "let" >>. opt (kw "rec") .>>. name .>>. many name .>> sym "="
        header .>>. expr >>= fun (((recFlag, id), args), rawValue) ->
            let value = List.foldBack (fun arg inner -> Lambda (arg, inner)) args rawValue
            match recFlag, value with
            | Some (), Lambda _ | None, _ ->
                kw "in" >>. expr |>> fun body ->
                    Let (Option.isSome recFlag, id, value, body)
            | Some (), _ -> fail "let rec expects a function"

    choice [ binding; lambda; conditional; pipeline ]

let rec private grammar : Lazy<P<Expr>> =
    lazy (buildExpr (fun stream -> grammar.Value stream))

let parseProgram source =
    match run (trivia >>. grammar.Value .>> eof) source with
    | Success (tree, _, _) -> Result.Ok tree
    | Failure (message, _, _) -> Result.Error message
