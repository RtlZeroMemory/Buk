# Unrelated finding

P3: a later match arm calling a typed Never function receives SEM064 before
borrowed-result classification. Owner: BodyBinding match result type admission
and its terminalRoot use. This slice uses the already supported `trap` neighbor.

```buk
module Main;
func Stop(): Never { trap; }
export func Main(): i32 {
    return match true { true => 42, false => Stop(), };
}
```

Observed while constructing the diverging-arm fixture: SEM064, expected arm type
agreement after excluding the non-returning arm. The original fixture and its
executed result remain in `.buk/reviews/borrow-aliases-001/boundaries-1/`.
No production repair of general typed-Never admission is claimed here.
