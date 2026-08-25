namespace Buk.SourceSyntax

open System
open Buk.Base

type TriviaKind =
    | Whitespace
    | LineComment
    | BlockComment

type TokenKind =
    | ModuleKeyword
    | ExportKeyword
    | FuncKeyword
    | ReturnKeyword
    | Identifier
    | Integer
    | Semicolon
    | Colon
    | Dot
    | LeftParen
    | RightParen
    | LeftBrace
    | RightBrace
    | Invalid
    | EndOfFile

type Token =
    { Kind: TokenKind
      Text: string
      Range: TextRange }

type Lexeme =
    | Trivia of TriviaKind * string * TextRange
    | Token of Token

type SyntaxDiagnostic =
    { Id: string
      Range: TextRange
      Message: string }

type MissingToken =
    { Expected: TokenKind
      Range: TextRange }

type FunctionSyntax =
    { ExportKeyword: Token option
      Name: Token option
      Parameters: Token list
      ReturnType: Token option
      ReturnValue: Token option
      Range: TextRange }

type SyntaxTree =
    { FileId: SourceFileId
      ModulePath: Token list
      Functions: FunctionSyntax list
      Lexemes: Lexeme array
      Missing: MissingToken list
      Diagnostics: SyntaxDiagnostic list }

[<RequireQualifiedAccess>]
module Lexer =
    let private keyword text =
        match text with
        | "module" -> ModuleKeyword
        | "export" -> ExportKeyword
        | "func" -> FuncKeyword
        | "return" -> ReturnKeyword
        | _ -> Identifier

    let lex source =
        let text = Text.content source
        let items = ResizeArray<Lexeme>()
        let diagnostics = ResizeArray<SyntaxDiagnostic>()
        let mutable index = 0

        let addToken kind start finish =
            items.Add(
                Token
                    { Kind = kind
                      Text = text.Substring(start, finish - start)
                      Range = TextRange.create start (finish - start) }
            )

        while index < text.Length do
            let start = index
            let current = text[index]

            if Char.IsWhiteSpace current then
                while index < text.Length && Char.IsWhiteSpace text[index] do
                    index <- index + 1

                items.Add(
                    Trivia(Whitespace, text.Substring(start, index - start), TextRange.create start (index - start))
                )
            elif current = '/' && index + 1 < text.Length && text[index + 1] = '/' then
                index <- index + 2

                while index < text.Length && text[index] <> '\n' do
                    index <- index + 1

                items.Add(
                    Trivia(LineComment, text.Substring(start, index - start), TextRange.create start (index - start))
                )
            elif current = '/' && index + 1 < text.Length && text[index + 1] = '*' then
                index <- index + 2

                while index + 1 < text.Length && not (text[index] = '*' && text[index + 1] = '/') do
                    index <- index + 1

                if index + 1 < text.Length then
                    index <- index + 2
                else
                    index <- text.Length

                    diagnostics.Add(
                        { Id = "LEX002"
                          Range = TextRange.create start (index - start)
                          Message = "unterminated block comment" }
                    )

                items.Add(
                    Trivia(BlockComment, text.Substring(start, index - start), TextRange.create start (index - start))
                )
            elif Char.IsLetter current || current = '_' then
                index <- index + 1

                while index < text.Length && (Char.IsLetterOrDigit text[index] || text[index] = '_') do
                    index <- index + 1

                addToken (keyword (text.Substring(start, index - start))) start index
            elif Char.IsDigit current then
                index <- index + 1

                while index < text.Length && Char.IsLetterOrDigit text[index] do
                    index <- index + 1

                if text.Substring(start, index - start) |> Seq.forall Char.IsDigit then
                    addToken Integer start index
                else
                    addToken Invalid start index

                    diagnostics.Add(
                        { Id = "LEX003"
                          Range = TextRange.create start (index - start)
                          Message = "malformed integer literal" }
                    )
            else
                index <- index + 1

                match current with
                | ';' -> addToken Semicolon start index
                | ':' -> addToken Colon start index
                | '.' -> addToken Dot start index
                | '(' -> addToken LeftParen start index
                | ')' -> addToken RightParen start index
                | '{' -> addToken LeftBrace start index
                | '}' -> addToken RightBrace start index
                | _ ->
                    addToken Invalid start index

                    diagnostics.Add(
                        { Id = "LEX001"
                          Range = TextRange.create start 1
                          Message = $"invalid character '{current}'" }
                    )

        items.Add(
            Token
                { Kind = EndOfFile
                  Text = ""
                  Range = TextRange.create text.Length 0 }
        )

        items.ToArray(), diagnostics |> Seq.toList

    let reconstruct lexemes =
        lexemes
        |> Array.choose (function
            | Trivia(_, text, _) -> Some text
            | Token token -> if token.Kind = EndOfFile then None else Some token.Text)
        |> String.concat ""

[<RequireQualifiedAccess>]
module Parser =
    let parse source =
        let lexemes, lexicalDiagnostics = Lexer.lex source

        let tokens =
            lexemes
            |> Array.choose (function
                | Token token -> Some token
                | Trivia _ -> None)

        let diagnostics = ResizeArray<SyntaxDiagnostic>(lexicalDiagnostics)
        let missing = ResizeArray<MissingToken>()
        let functions = ResizeArray<FunctionSyntax>()
        let mutable position = 0

        let current () =
            tokens[Math.Min(position, tokens.Length - 1)]

        let at kind = (current ()).Kind = kind

        let advance () =
            let token = current ()

            if token.Kind <> EndOfFile then
                position <- position + 1

            token

        let expect id kind message =
            if at kind then
                Some(advance ())
            else
                let range = TextRange.create (current ()).Range.Start 0
                missing.Add({ Expected = kind; Range = range })

                diagnostics.Add(
                    { Id = id
                      Range = range
                      Message = message }
                )

                None

        let modulePath =
            if at ModuleKeyword then
                advance () |> ignore
                let names = ResizeArray<Token>()

                match expect "SYN002" Identifier "expected module name" with
                | Some name -> names.Add name
                | None -> ()

                while at Dot do
                    advance () |> ignore

                    match expect "SYN002" Identifier "expected module path segment" with
                    | Some name -> names.Add name
                    | None -> ()

                expect "SYN003" Semicolon "expected ';' after module declaration" |> ignore

                names |> Seq.toList
            else
                diagnostics.Add(
                    { Id = "SYN001"
                      Range = (current ()).Range
                      Message = "expected module declaration" }
                )

                []

        while not (at EndOfFile) do
            let start = (current ()).Range.Start

            let exportKeyword = if at ExportKeyword then Some(advance ()) else None

            if not (at FuncKeyword) then
                diagnostics.Add(
                    { Id = "SYN004"
                      Range = (current ()).Range
                      Message = "expected function declaration" }
                )

                advance () |> ignore
            else
                advance () |> ignore
                let name = expect "SYN005" Identifier "expected function name"
                expect "SYN006" LeftParen "expected '('" |> ignore
                let parameters = ResizeArray<Token>()

                while not (at RightParen) && not (at EndOfFile) && not (at LeftBrace) do
                    parameters.Add(advance ())

                expect "SYN007" RightParen "expected ')'" |> ignore
                expect "SYN008" Colon "expected ':' before return type" |> ignore

                let returnType = expect "SYN009" Identifier "expected return type"

                expect "SYN010" LeftBrace "expected '{'" |> ignore
                expect "SYN011" ReturnKeyword "expected return statement" |> ignore

                let returnValue = expect "SYN012" Integer "expected integer return value"

                expect "SYN013" Semicolon "expected ';' after return value" |> ignore
                let closing = expect "SYN014" RightBrace "expected '}'"

                let finish =
                    closing
                    |> Option.map (fun token -> TextRange.finish token.Range)
                    |> Option.defaultValue (current ()).Range.Start

                functions.Add
                    { ExportKeyword = exportKeyword
                      Name = name
                      Parameters = parameters |> Seq.toList
                      ReturnType = returnType
                      ReturnValue = returnValue
                      Range = TextRange.create start (Math.Max(0, finish - start)) }

        { FileId = Text.fileId source
          ModulePath = modulePath
          Functions = functions |> Seq.toList
          Lexemes = lexemes
          Missing = missing |> Seq.toList
          Diagnostics = diagnostics |> Seq.toList }

    let dump tree =
        let moduleName =
            match tree.ModulePath with
            | [] -> "<missing>"
            | names -> names |> List.map _.Text |> String.concat "."

        let functions =
            tree.Functions
            |> List.map (fun value -> value.Name |> Option.map _.Text |> Option.defaultValue "<missing>")
            |> String.concat ","

        $"File(Module={moduleName};Functions=[{functions}];Diagnostics={tree.Diagnostics.Length})"
