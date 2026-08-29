#ifndef BUK_FFI_BASIC_H
#define BUK_FFI_BASIC_H

struct Point {
    int x;
    long y;
};

union Number {
    long long integer;
    double real;
};

int add_point(const struct Point *point, int delta);
int sum_four(const int values[4]);

#endif
