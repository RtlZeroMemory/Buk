typedef unsigned long long U; __declspec(dllimport) void* GetProcessHeap(void); __declspec(dllimport) void* HeapAlloc(void*,unsigned int,U); __declspec(dllimport) void* HeapReAlloc(void*,unsigned int,void*,U); __declspec(dllimport) int HeapFree(void*,unsigned int,void*);
void* buk_oracle_allocate_v1(void*,U); void buk_oracle_retire_v1(void*); void* buk_oracle_resize_v1(void*,void*,U); void* buk_oracle_region_enter_v1(U); void* buk_oracle_region_child_v1(void*,U); void buk_oracle_region_end_v1(void*);
#define alloc(n) ((unsigned char*)buk_oracle_allocate_v1(GetProcessHeap(),(n)))
#define release(p) buk_oracle_retire_v1(p)
#define resize(p,n) ((unsigned char*)buk_oracle_resize_v1(GetProcessHeap(),(p),(n)))
#define ORACLE 1
static unsigned char* ended_creator(void) { unsigned char* p=buk_oracle_region_enter_v1(64); unsigned char* c=buk_oracle_region_child_v1(p,8); c[0]=42; buk_oracle_region_end_v1(p); return c; }
int oracle_probe(void) { unsigned char* a=buk_oracle_region_enter_v1(64); unsigned char* b=buk_oracle_region_enter_v1(64); unsigned char* c=buk_oracle_region_child_v1(a,8); b[0]=42; c[0]=42; buk_oracle_region_end_v1(a); if(c[0]!=221 || b[0]!=42) return 2; unsigned char* d=buk_oracle_region_enter_v1(64); if(d==a) return 3; buk_oracle_region_end_v1(b); buk_oracle_region_end_v1(d); return 42; }
