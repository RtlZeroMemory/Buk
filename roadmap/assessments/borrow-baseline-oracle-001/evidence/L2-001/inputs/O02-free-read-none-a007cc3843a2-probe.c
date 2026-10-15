typedef unsigned long long U; __declspec(dllimport) void* GetProcessHeap(void); __declspec(dllimport) void* HeapAlloc(void*,unsigned int,U); __declspec(dllimport) void* HeapReAlloc(void*,unsigned int,void*,U); __declspec(dllimport) int HeapFree(void*,unsigned int,void*);
#define alloc(n) ((unsigned char*)HeapAlloc(GetProcessHeap(),0,(n)))
#define release(p) HeapFree(GetProcessHeap(),0,(p))
#define resize(p,n) ((unsigned char*)HeapReAlloc(GetProcessHeap(),0,(p),(n)))
#define ORACLE 0
int oracle_probe(void) { unsigned char* p=alloc(128); p[64]=42; release(p); return ((volatile unsigned char*)p)[64]; }
