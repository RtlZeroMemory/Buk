typedef unsigned long long U; __declspec(dllimport) void* GetProcessHeap(void); __declspec(dllimport) void* HeapAlloc(void*,unsigned int,U); __declspec(dllimport) void* HeapReAlloc(void*,unsigned int,void*,U); __declspec(dllimport) int HeapFree(void*,unsigned int,void*);
#define alloc(n) ((unsigned char*)HeapAlloc(GetProcessHeap(),0,(n)))
#define release(p) HeapFree(GetProcessHeap(),0,(p))
#define resize(p,n) ((unsigned char*)HeapReAlloc(GetProcessHeap(),0,(p),(n)))
#define ORACLE 0
int oracle_probe(void) { unsigned char* p=alloc(255); if(!p) return 2; if(255>0) { p[0]=42; if(p[0]!=42) return 3; } release(p); return 42; }
