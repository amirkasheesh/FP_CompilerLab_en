module PipeLang.Ast

type UnaryOp =
    | Neg
    | Not

type BinaryOp =
    | Add
    | Sub
    | Mul
    | Div
    | Mod
    | Eq
    | Ne
    | Lt
    | Le
    | Gt
    | Ge
    | And
    | Or

type Expr =
    | IntLit of bigint
    | StrLit of string
    | BoolLit of bool
    | ListLit of Expr list
    | Var of string
    | Lambda of param: string * body: Expr
    | Apply of func: Expr * arg: Expr
    | Let of isRec: bool * name: string * value: Expr * body: Expr
    | If of condition: Expr * thenBranch: Expr * elseBranch: Expr
    | Unary of UnaryOp * Expr
    | Binary of BinaryOp * Expr * Expr
