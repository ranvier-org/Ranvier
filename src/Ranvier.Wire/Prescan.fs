module internal Ranvier.Wire.Prescan

#if !FABLE_COMPILER && NET10_0_OR_GREATER
open System
open System.Numerics
open System.Runtime.CompilerServices
open System.Runtime.InteropServices
open System.Runtime.Intrinsics

[<MethodImpl(MethodImplOptions.AggressiveInlining)>]
let private plainEnd (span: ReadOnlySpan<char>, start: int) =
    let units = MemoryMarshal.Cast<char, uint16> span
    let mutable i = start
    let mutable stop = -1

    if Vector512.IsHardwareAccelerated then
        while stop < 0 && i <= units.Length - 32 do
            let lanes = Vector512.LoadUnsafe (&MemoryMarshal.GetReference units, unativeint i)

            let mask =
                Vector512.Equals (lanes, Vector512.Create 34us)
                ||| Vector512.Equals (lanes, Vector512.Create 92us)
                ||| Vector512.GreaterThanOrEqual (lanes, Vector512.Create 0xD800us)

            let bits = Vector512.ExtractMostSignificantBits mask

            if bits <> 0UL then
                stop <- i + BitOperations.TrailingZeroCount bits
            else
                i <- i + 32

    if Vector256.IsHardwareAccelerated then
        while stop < 0 && i <= units.Length - 16 do
            let lanes = Vector256.LoadUnsafe (&MemoryMarshal.GetReference units, unativeint i)

            let mask =
                Vector256.Equals (lanes, Vector256.Create 34us)
                ||| Vector256.Equals (lanes, Vector256.Create 92us)
                ||| Vector256.GreaterThanOrEqual (lanes, Vector256.Create 0xD800us)

            let bits = Vector256.ExtractMostSignificantBits mask

            if bits <> 0u then
                stop <- i + BitOperations.TrailingZeroCount bits
            else
                i <- i + 16

    if Vector128.IsHardwareAccelerated then
        while stop < 0 && i <= units.Length - 8 do
            let lanes = Vector128.LoadUnsafe (&MemoryMarshal.GetReference units, unativeint i)

            let mask =
                Vector128.Equals (lanes, Vector128.Create 34us)
                ||| Vector128.Equals (lanes, Vector128.Create 92us)
                ||| Vector128.GreaterThanOrEqual (lanes, Vector128.Create 0xD800us)

            let bits = Vector128.ExtractMostSignificantBits mask

            if bits <> 0u then
                stop <- i + BitOperations.TrailingZeroCount bits
            else
                i <- i + 8

    if stop >= 0 then
        stop
    else
        while i < units.Length
              && units[i] <> 34us
              && units[i] <> 92us
              && units[i] < 0xD800us do
            i <- i + 1

        i
#endif

let private isHigh (code: int) =
    code >= 0xD800 && code <= 0xDBFF

let private isLow (code: int) =
    code >= 0xDC00 && code <= 0xDFFF

/// <summary>The value of the four hex digits at <c>start</c>, or -1.</summary>
let private hex4 (text: string) (start: int) =
    let mutable result = if start + 4 <= text.Length then 0 else -1
    let mutable i = start

    while result >= 0 && i < start + 4 do
        let c = text[i]

        let digit =
            if c >= '0' && c <= '9' then int c - int '0'
            elif c >= 'a' && c <= 'f' then int c - int 'a' + 10
            elif c >= 'A' && c <= 'F' then int c - int 'A' + 10
            else -1

        result <- if digit < 0 then -1 else result * 16 + digit
        i <- i + 1

    result

let private loneSurrogate = "A string in the wire text holds a lone surrogate."

/// <summary>
/// The first problem found in the text before parsing: nesting past <c>MaxDepth</c> or more than <c>MaxItems</c>
/// items (<c>WireError.Limit</c>), or a null text, a closing bracket without its opening one, or a string holding a
/// lone surrogate, raw or escaped (<c>WireError.Syntax</c>). Brackets and commas inside strings are skipped; other
/// malformed text is left to the parser.
/// </summary>
let check (limits: WireLimits) (text: string) : WireError option =
    let mutable depth = 0
    let mutable items = 0
    let mutable inString = false
    // 0: no high surrogate pending; 1: a raw one; 2: an escaped one. A pair is two raw or two escaped code units.
    let mutable pendingHigh = 0
    let mutable opened = false

    let mutable failure =
        if isNull text then
            Some (WireError.Syntax "The wire text is null.")
        else
            None

    let mutable i = 0

    while failure.IsNone && i < text.Length do
        let c = text[i]

        if inString then
            if
                pendingHigh = 0
                && c <> '\\'
                && c <> '"'
                && int c < 0xD800
            then
#if !FABLE_COMPILER && NET10_0_OR_GREATER
                i <- plainEnd (text.AsSpan (), i + 1) - 1
#else
                while i + 1 < text.Length
                      && (let next = text[i + 1] in next <> '\\' && next <> '"' && int next < 0xD800) do
                    i <- i + 1
#endif
            else
                // code: the code unit of a raw character or a \u escape, 0 for any other escape, -1 at the closing quote.
                // form: 1 for a raw character, 2 for an escape.
                let mutable form = 1

                let code =
                    if c = '\\' then
                        let escaped =
                            if i + 1 < text.Length && text[i + 1] = 'u' then
                                hex4 text (i + 2)
                            else
                                -1

                        i <- i + (if escaped >= 0 then 5 else 1)
                        form <- 2
                        max escaped 0
                    elif c = '"' then
                        inString <- false
                        -1
                    else
                        int c

                if pendingHigh <> 0 then
                    if isLow code && form = pendingHigh then
                        pendingHigh <- 0
                    else
                        failure <- Some (WireError.Syntax loneSurrogate)
                elif isHigh code then
                    pendingHigh <- form
                elif isLow code then
                    failure <- Some (WireError.Syntax loneSurrogate)
        elif c <> ' ' && c <> '\t' && c <> '\n' && c <> '\r' then
            if opened then
                opened <- false

                if c <> ']' && c <> '}' then
                    items <- items + 1

            match c with
            | '"' -> inString <- true
            | '['
            | '{' ->
                depth <- depth + 1
                opened <- true

                if depth > limits.MaxDepth then
                    failure <-
                        Some (
                            WireError.Limit (
                                "The wire text nests deeper than "
                                + string limits.MaxDepth
                                + " levels."
                            )
                        )
            | ']'
            | '}' ->
                depth <- depth - 1

                if depth < 0 then
                    failure <- Some (WireError.Syntax "The wire text closes more brackets than it opens.")
            | ',' -> items <- items + 1
            | _ -> ()

            if failure.IsNone && items > limits.MaxItems then
                failure <-
                    Some (
                        WireError.Limit (
                            "The wire text holds more than "
                            + string limits.MaxItems
                            + " items."
                        )
                    )

        i <- i + 1

    failure
