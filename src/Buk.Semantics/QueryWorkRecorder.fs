// What this file is:
// QueryWorkRecorder, the ordered work-charge collector shared by the query executor and workers.
// What it does:
// Coalesces consecutive unit charges and drains their ordered runs without deciding capacity.
// Why and how:
// Each worker owns one recorder. The canonical executor replays these exact runs, preserving
// distinct-charge observations and the first capacity crossing of serial recomputation.
namespace Buk.Semantics

type WorkCharge =
    { Limit: string
      Maximum: int
      Amount: int64
      Calls: int64
      Distinct: string option }

/// One compute/capture scope owns this mutable recorder; it is never shared between workers.
[<Sealed>]
type QueryWorkRecorder() =
    let charges = ResizeArray<WorkCharge>()
    let mutable runLimit = ""
    let mutable runMaximum = 0
    let mutable runCalls = 0L

    let flush () =
        if runCalls > 0L then
            charges.Add
                { Limit = runLimit
                  Maximum = runMaximum
                  Amount = runCalls
                  Calls = runCalls
                  Distinct = None }

            runCalls <- 0L

    member _.Record(limit: string, maximum: int, amount: int64, calls: int64, distinct: string option) =
        if Option.isNone distinct && amount = calls then
            if not (runCalls > 0L && runLimit = limit && runMaximum = maximum) then
                flush ()
                runLimit <- limit
                runMaximum <- maximum

            runCalls <- runCalls + calls
        else
            flush ()

            charges.Add
                { Limit = limit
                  Maximum = maximum
                  Amount = amount
                  Calls = calls
                  Distinct = distinct }

    /// Flushes and drains; a second Take without new Record calls is empty.
    member _.Take() =
        flush ()
        let result = List.ofSeq charges
        charges.Clear()
        result
