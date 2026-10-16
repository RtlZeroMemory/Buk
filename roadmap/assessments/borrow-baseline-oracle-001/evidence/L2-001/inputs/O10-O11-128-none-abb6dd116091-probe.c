typedef unsigned long long U; __declspec(dllimport) void* GetProcessHeap(void); __declspec(dllimport) void* HeapAlloc(void*,unsigned int,U); __declspec(dllimport) void* HeapReAlloc(void*,unsigned int,void*,U); __declspec(dllimport) int HeapFree(void*,unsigned int,void*);
#define alloc(n) ((unsigned char*)HeapAlloc(GetProcessHeap(),0,(n)))
#define release(p) HeapFree(GetProcessHeap(),0,(p))
#define resize(p,n) ((unsigned char*)HeapReAlloc(GetProcessHeap(),0,(p),(n)))
#define ORACLE 0
int oracle_probe(void) { unsigned char* p=alloc(128); p[0]=42; unsigned char* q=resize(p,128); if(!q) return 2; if(ORACLE && q==p) return 3; if(128>0 && q[0]!=42) return 4; if(ORACLE && ((volatile unsigned char*)p)[0]!=221) return 5; release(q); return 42; }
