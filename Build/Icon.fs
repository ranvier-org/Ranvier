module Ranvier.Build.Icon

open System
open System.Buffers.Binary
open System.IO
open System.IO.Compression
open System.Text

let private size = 128
let private scale = 16
let private side = size * scale

let private ellipseRows left top right bottom span =
    let width, height = right - left, bottom - top
    let a, b = int64 width, int64 height

    let error x y =
        let x, y = int64 x, int64 y
        abs (b * b * x * x + a * a * y * y - a * a * b * b)

    let mutable x, y = width, height % 2
    let mutable previousY = -1
    let mutable drawing = true

    while drawing do
        if y <> previousY then
            let startX = left + (width - x) / 2
            let endX = left + (width + x) / 2
            span (top + (height - y) / 2) startX endX
            span (top + (height + y) / 2) startX endX
            previousY <- y

        if x = width % 2 && y = height then
            drawing <- false
        elif x < 2 then
            y <- y + 2
        else
            let up, diagonal, across = error x (y + 2), error (x - 2) (y + 2), error (x - 2) y

            if across < min up diagonal then
                x <- x - 2
            elif diagonal < up then
                x <- x - 2
                y <- y + 2
            else
                y <- y + 2

let private geometry () =
    let pixels = Array.zeroCreate<byte>(side * side)

    let span ink y left right =
        Array.Fill (pixels, ink, y * side + left, right - left + 1)

    let grid = float side / 32.
    let corner = int (7. * grid)

    ellipseRows 0 0 (2 * corner) (2 * corner) (fun y left _ ->
        if y <= corner then
            span 1uy y left (side - 1 - left)
            span 1uy (side - 1 - y) left (side - 1 - left))

    for y in corner .. side - 1 - corner do
        span 1uy y 0 (side - 1)

    let disk ink radius x y =
        let bound n =
            int (n * grid)

        ellipseRows (bound (x - radius)) (bound (y - radius)) (bound (x + radius)) (bound (y + radius)) (span ink)

    let strokeWidth = 3.6
    let letterDisk = disk 2uy (strokeWidth / 2.)
    let stemX, stemTop, stemBottom = 10.5, 13.5, 24.
    letterDisk stemX stemBottom
    letterDisk stemX stemTop
    let width = int (Math.Round (strokeWidth * grid))
    let left = int (stemX * grid) - width / 2

    for y in int (stemTop * grid) .. int (stemBottom * grid) do
        span 2uy y left (left + width - 1)

    for i in 0..200 do
        let t = float i / 200.
        let u = 1. - t

        let cubic a b c d =
            u ** 3. * a
            + 3. * u * u * t * b
            + 3. * u * t * t * c
            + t ** 3. * d

        letterDisk (cubic 10.5 10.5 12.9 17.) (cubic 17.5 14.3 12.5 12.5)

    disk 3uy 2.4 22. 22.5
    pixels

let private weights position =
    let center = (float position + 0.5) * float scale
    let radius = 3 * scale
    let first = max 0 (int (center - float radius + 0.5))
    let last = min side (int (center + float radius + 0.5))

    let sinc x =
        if x = 0. then 1. else sin (Math.PI * x) / (Math.PI * x)

    let taps =
        Array.init (last - first) (fun i ->
            let x = (float (first + i) + 0.5 - center) / float scale
            sinc x * sinc (x / 3.))

    let sum = Array.sum taps

    first,
    taps
    |> Array.map (fun w -> int (Math.Round (w / sum * 4194304., MidpointRounding.AwayFromZero)))

let private resample (source: byte[]) =
    let taps = Array.init size weights

    let palette =
        [|
            [| 0; 0; 0; 0 |]
            [| 13; 17; 24; 255 |]
            [| 235; 243; 247; 255 |]
            [| 100; 217; 238; 255 |]
        |]

    let clipped sum =
        byte (Math.Clamp (sum >>> 22, 0, 255))

    let horizontal = Array.zeroCreate<byte>(size * side * 4)

    for y in 0 .. side - 1 do
        for x in 0 .. size - 1 do
            let first, coeff = taps[x]

            for channel in 0..3 do
                let mutable sum = 1 <<< 21

                for i in 0 .. coeff.Length - 1 do
                    let ink = int source[y * side + first + i]
                    sum <- sum + coeff[i] * palette[ink][channel]

                horizontal[(y * size + x) * 4 + channel] <- clipped sum

    let stride = 1 + 4 * size
    let rows = Array.zeroCreate<byte>(size * stride)

    for y in 0 .. size - 1 do
        let first, coeff = taps[y]

        for x in 0 .. size - 1 do
            let start = y * stride + 1 + x * 4

            for channel in 0..3 do
                let mutable sum = 1 <<< 21

                for i in 0 .. coeff.Length - 1 do
                    sum <-
                        sum
                        + coeff[i]
                          * int horizontal[((first + i) * size + x) * 4 + channel]

                rows[start + channel] <- clipped sum

            let alpha = int rows[start + 3]

            if alpha > 0 && alpha < 255 then
                for channel in 0..2 do
                    rows[start + channel] <- byte (min 255 (int rows[start + channel] * 255 / alpha))

    rows

let private writePng path (scanlines: byte[]) =
    use png = new MemoryStream ()

    let uint32be value =
        let bytes = Array.zeroCreate<byte> 4
        BinaryPrimitives.WriteUInt32BigEndian (bytes, value)
        bytes

    let chunk (name: string) (data: byte[]) =
        let tag = Encoding.ASCII.GetBytes (name)
        png.Write (uint32be (uint32 data.Length))
        png.Write (tag)
        png.Write (data)
        let mutable crc = UInt32.MaxValue

        for bytes in [ tag; data ] do
            for b in bytes do
                crc <- crc ^^^ uint32 b

                for _ in 1..8 do
                    crc <-
                        (crc >>> 1)
                        ^^^ (if crc &&& 1u = 0u then 0u else 0xedb88320u)

        png.Write (uint32be (~~~crc))

    png.Write ([| 137uy; 80uy; 78uy; 71uy; 13uy; 10uy; 26uy; 10uy |])

    chunk
        "IHDR"
        (Array.concat
            [
                uint32be (uint32 size)
                uint32be (uint32 size)
                [| 8uy; 6uy; 0uy; 0uy; 0uy |]
            ])

    use payload = new MemoryStream ()

    do
        use z = new ZLibStream (payload, CompressionLevel.SmallestSize, true)
        z.Write (scanlines)

    chunk "IDAT" (payload.ToArray ())
    chunk "IEND" [||]
    File.WriteAllBytes (path, png.ToArray ())

let render root =
    geometry ()
    |> resample
    |> writePng (Path.Combine (root, "brand/icon/ranvier-icon.png"))
