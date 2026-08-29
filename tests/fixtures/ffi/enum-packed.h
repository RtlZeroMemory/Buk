enum Mode {
    MODE_NONE = 0,
    MODE_FAST = 4,
    MODE_ALL = -1
};

struct __attribute__((packed)) PackedPair {
    char tag;
    int value;
};

size_t count_values(const struct PackedPair *values, size_t count);
size_t count_values_nonnull(const struct PackedPair * _Nonnull values, size_t count);
