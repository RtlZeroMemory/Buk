; ModuleID = 'Main'
source_filename = "Main"
target datalayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
target triple = "x86_64-pc-windows-msvc"

%buk_system_allocator_context = type { ptr, i64 }
%buk_async_frame_header = type { i8, i32, ptr, ptr, ptr, i32, i32, i32, ptr, ptr, ptr, i32, i8, i8 }
%buk_async_scheduler = type { ptr, i64, i64, ptr, i64, i64, i64, i64, i8, i8, i8, i64 }
%buk_type_139 = type { ptr, i64 }
%buk_type_146 = type { i32, ptr }
%buk_exit_279 = type { i1, %buk_unit }
%buk_unit = type {}
%buk_type_144 = type { i8, i32 }
%buk_type_140 = type { ptr, i64, i64, i64, i64, i64, i64 }
%buk_exit_280 = type { i1, i32 }
%buk_captured_allocator = type { i64, i64 }
%buk_type_147 = type { ptr, ptr, ptr }
%buk_callable_exit_147 = type { i8, %buk_unit }
%buk_type_64 = type { i32 }

@__buk_runtime_instrumentation_poison_quarantine_v1 = constant i8 1
@__buk_async_abi_9c2293f1981be2610b4c674506d62dfdea467add763aed47a22b27b27931e7be = external global i8
@__buk_abi_requirements = private constant [1 x ptr] [ptr @__buk_async_abi_9c2293f1981be2610b4c674506d62dfdea467add763aed47a22b27b27931e7be]
@llvm.used = appending global [1 x ptr] [ptr @__buk_abi_requirements], section "llvm.metadata"
@__buk_process_argument_count = global i64 0
@__buk_process_argument_values = global ptr null
@buk_oracle_quarantine_v1 = global ptr null
@__buk_oracle_violation_message = private constant [32 x i8] c"BUK_RUNTIME_ORACLE_VIOLATION_V1\0A"
@buk_system_allocator_provider = private constant { i64, ptr, ptr, ptr } { i64 1, ptr @buk_system_allocator_allocate, ptr @buk_system_allocator_resize, ptr @buk_system_allocator_reclaim }
@buk_scratch_allocator_provider = private constant { i64, ptr, ptr, ptr } { i64 1, ptr @buk_scratch_allocator_allocate, ptr @buk_scratch_allocator_resize, ptr @buk_scratch_allocator_reclaim }

declare void @ExitProcess(i32)

define void @buk.trap() {
entry:
  call void @ExitProcess(i32 103)
  unreachable
}

declare i32 @lstrlenW(ptr)

declare ptr @GetCommandLineW()

declare ptr @CommandLineToArgvW(ptr, ptr)

declare ptr @LocalFree(ptr)

declare ptr @GetProcessHeap()

declare ptr @HeapAlloc(ptr, i32, i64)

declare ptr @HeapReAlloc(ptr, i32, ptr, i64)

declare i32 @HeapFree(ptr, i32, ptr)

define ptr @buk_oracle_allocate_v1(ptr %0, i64 %1) {
entry:
  %oracle_size_fits = icmp ule i64 %1, -73
  br i1 %oracle_size_fits, label %fits, label %failed

fits:                                             ; preds = %entry
  %oracle_physical_bytes = add i64 %1, 72
  %oracle_reservation = call ptr @HeapAlloc(ptr %0, i32 0, i64 %oracle_physical_bytes)
  %oracle_allocated = icmp ne ptr %oracle_reservation, null
  br i1 %oracle_allocated, label %accepted, label %failed

failed:                                           ; preds = %fits, %entry
  ret ptr null

accepted:                                         ; preds = %fits
  %oracle_usable = getelementptr i8, ptr %oracle_reservation, i64 64
  %oracle_field = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_reservation, i32 0, i32 1
  store ptr %oracle_usable, ptr %oracle_field, align 8
  %oracle_field1 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_reservation, i32 0, i32 2
  store i64 %1, ptr %oracle_field1, align 8
  %oracle_field2 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_reservation, i32 0, i32 3
  store i64 0, ptr %oracle_field2, align 8
  %oracle_field3 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_reservation, i32 0, i32 4
  store ptr null, ptr %oracle_field3, align 8
  %oracle_front_guard = getelementptr i8, ptr %oracle_reservation, i64 48
  store i64 -4982089500409860083, ptr %oracle_front_guard, align 8
  %oracle_front_guard4 = getelementptr i8, ptr %oracle_reservation, i64 56
  store i64 -4982089500409860083, ptr %oracle_front_guard4, align 8
  %oracle_tail_guard = getelementptr i8, ptr %oracle_usable, i64 %1
  store i64 -4982089500409860083, ptr %oracle_tail_guard, align 1
  br label %oracle_register

oracle_register:                                  ; preds = %oracle_register, %accepted
  %oracle_head = load atomic ptr, ptr @buk_oracle_quarantine_v1 seq_cst, align 8
  %oracle_field5 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_reservation, i32 0, i32 0
  store ptr %oracle_head, ptr %oracle_field5, align 8
  %2 = cmpxchg ptr @buk_oracle_quarantine_v1, ptr %oracle_head, ptr %oracle_reservation seq_cst seq_cst, align 8
  %oracle_registered6 = extractvalue { ptr, i1 } %2, 1
  br i1 %oracle_registered6, label %oracle_registered, label %oracle_register

oracle_registered:                                ; preds = %oracle_register
  ret ptr %oracle_usable
}

define void @buk_oracle_retire_v1(ptr %0) {
entry:
  %oracle_pointer_present = icmp ne ptr %0, null
  br i1 %oracle_pointer_present, label %present, label %complete

present:                                          ; preds = %entry
  %oracle_owner = call ptr @buk_oracle_find_v1(ptr %0)
  %oracle_known_pointer = icmp ne ptr %oracle_owner, null
  br i1 %oracle_known_pointer, label %oracle_known, label %oracle_violation

complete:                                         ; preds = %oracle_bytes_done, %entry
  ret void

oracle_known:                                     ; preds = %present
  %oracle_field = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_owner, i32 0, i32 3
  %1 = atomicrmw xchg ptr %oracle_field, i64 3 seq_cst, align 8
  %oracle_first_retirement = icmp eq i64 %1, 0
  br i1 %oracle_first_retirement, label %oracle_live, label %oracle_violation1

oracle_violation:                                 ; preds = %present
  call void @buk_oracle_violation_v1()
  unreachable

oracle_live:                                      ; preds = %oracle_known
  %oracle_field2 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_owner, i32 0, i32 2
  %oracle_metadata = load i64, ptr %oracle_field2, align 8
  br label %oracle_bytes

oracle_violation1:                                ; preds = %oracle_known
  call void @buk_oracle_violation_v1()
  unreachable

oracle_bytes:                                     ; preds = %oracle_byte, %oracle_live
  %oracle_index = phi i64 [ 0, %oracle_live ], [ %oracle_next, %oracle_byte ]
  %oracle_more = icmp ult i64 %oracle_index, %oracle_metadata
  br i1 %oracle_more, label %oracle_byte, label %oracle_bytes_done

oracle_byte:                                      ; preds = %oracle_bytes
  %oracle_poison_address = getelementptr i8, ptr %0, i64 %oracle_index
  store volatile i8 -35, ptr %oracle_poison_address, align 1
  %oracle_next = add i64 %oracle_index, 1
  br label %oracle_bytes

oracle_bytes_done:                                ; preds = %oracle_bytes
  %oracle_field3 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_owner, i32 0, i32 3
  store atomic i64 1, ptr %oracle_field3 release, align 8
  br label %complete
}

define ptr @buk_oracle_region_child_v1(ptr %0, i64 %1) {
entry:
  %oracle_parent = call ptr @buk_oracle_find_v1(ptr %0)
  %oracle_parent_known = icmp ne ptr %oracle_parent, null
  br i1 %oracle_parent_known, label %oracle_parent_present, label %oracle_violation

oracle_parent_present:                            ; preds = %entry
  %oracle_field = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_parent, i32 0, i32 3
  %oracle_metadata = load atomic i64, ptr %oracle_field seq_cst, align 8
  %oracle_parent_live = icmp eq i64 %oracle_metadata, 0
  br i1 %oracle_parent_live, label %oracle_parent_active, label %oracle_violation1

oracle_violation:                                 ; preds = %entry
  call void @buk_oracle_violation_v1()
  unreachable

oracle_parent_active:                             ; preds = %oracle_parent_present
  %oracle_heap = call ptr @GetProcessHeap()
  %oracle_child = call ptr @buk_oracle_allocate_v1(ptr %oracle_heap, i64 %1)
  %oracle_child_reserved = icmp ne ptr %oracle_child, null
  br i1 %oracle_child_reserved, label %oracle_child_ready, label %oracle_violation2

oracle_violation1:                                ; preds = %oracle_parent_present
  call void @buk_oracle_violation_v1()
  unreachable

oracle_child_ready:                               ; preds = %oracle_parent_active
  %oracle_child_record = call ptr @buk_oracle_find_v1(ptr %oracle_child)
  %oracle_field3 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_child_record, i32 0, i32 4
  store ptr %0, ptr %oracle_field3, align 8
  ret ptr %oracle_child

oracle_violation2:                                ; preds = %oracle_parent_active
  call void @buk_oracle_violation_v1()
  unreachable
}

define void @buk_oracle_region_end_v1(ptr %0) {
entry:
  %oracle_region_entered = icmp ne ptr %0, null
  br i1 %oracle_region_entered, label %present, label %complete

present:                                          ; preds = %entry
  call void @buk_oracle_sweep_v1()
  %oracle_head = load atomic ptr, ptr @buk_oracle_quarantine_v1 seq_cst, align 8
  br label %children

complete:                                         ; preds = %end_parent, %entry
  ret void

children:                                         ; preds = %next_child, %present
  %oracle_child_node = phi ptr [ %oracle_head, %present ], [ %oracle_metadata6, %next_child ]
  %oracle_child_present = icmp ne ptr %oracle_child_node, null
  br i1 %oracle_child_present, label %inspect_child, label %end_parent

inspect_child:                                    ; preds = %children
  %oracle_field = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_child_node, i32 0, i32 4
  %oracle_metadata = load ptr, ptr %oracle_field, align 8
  %oracle_field1 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_child_node, i32 0, i32 3
  %oracle_metadata2 = load atomic i64, ptr %oracle_field1 seq_cst, align 8
  %oracle_child_of_parent = icmp eq ptr %oracle_metadata, %0
  %oracle_child_active = icmp eq i64 %oracle_metadata2, 0
  %oracle_end_child = and i1 %oracle_child_of_parent, %oracle_child_active
  br i1 %oracle_end_child, label %end_child, label %next_child

end_child:                                        ; preds = %inspect_child
  %oracle_field3 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_child_node, i32 0, i32 1
  %oracle_metadata4 = load ptr, ptr %oracle_field3, align 8
  call void @buk_oracle_region_end_v1(ptr %oracle_metadata4)
  br label %next_child

next_child:                                       ; preds = %end_child, %inspect_child
  %oracle_field5 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_child_node, i32 0, i32 0
  %oracle_metadata6 = load ptr, ptr %oracle_field5, align 8
  br label %children

end_parent:                                       ; preds = %children
  call void @buk_oracle_retire_v1(ptr %0)
  br label %complete
}

define ptr @buk_oracle_resize_v1(ptr %0, ptr %1, i64 %2) {
entry:
  %oracle_resize_owner = call ptr @buk_oracle_find_v1(ptr %1)
  %oracle_resize_known = icmp ne ptr %oracle_resize_owner, null
  br i1 %oracle_resize_known, label %oracle_resize_present, label %oracle_violation

oracle_resize_present:                            ; preds = %entry
  %oracle_field = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_resize_owner, i32 0, i32 3
  %oracle_metadata = load atomic i64, ptr %oracle_field seq_cst, align 8
  %oracle_resize_live = icmp eq i64 %oracle_metadata, 0
  br i1 %oracle_resize_live, label %oracle_resize_active, label %oracle_violation1

oracle_violation:                                 ; preds = %entry
  call void @buk_oracle_violation_v1()
  unreachable

oracle_resize_active:                             ; preds = %oracle_resize_present
  %oracle_field2 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_resize_owner, i32 0, i32 2
  %oracle_metadata3 = load i64, ptr %oracle_field2, align 8
  %oracle_heap_supplied = icmp ne ptr %0, null
  %oracle_heap = call ptr @GetProcessHeap()
  %oracle_resize_heap = select i1 %oracle_heap_supplied, ptr %0, ptr %oracle_heap
  %oracle_replacement = call ptr @buk_oracle_allocate_v1(ptr %oracle_resize_heap, i64 %2)
  %oracle_resize_succeeded = icmp ne ptr %oracle_replacement, null
  br i1 %oracle_resize_succeeded, label %copied, label %failed

oracle_violation1:                                ; preds = %oracle_resize_present
  call void @buk_oracle_violation_v1()
  unreachable

copied:                                           ; preds = %oracle_resize_active
  %oracle_replacement_record = call ptr @buk_oracle_find_v1(ptr %oracle_replacement)
  %oracle_field4 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_resize_owner, i32 0, i32 4
  %oracle_metadata5 = load ptr, ptr %oracle_field4, align 8
  %oracle_field6 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_replacement_record, i32 0, i32 4
  store ptr %oracle_metadata5, ptr %oracle_field6, align 8
  %oracle_copy_old = icmp ult i64 %oracle_metadata3, %2
  %oracle_copy_bytes = select i1 %oracle_copy_old, i64 %oracle_metadata3, i64 %2
  br label %oracle_bytes

failed:                                           ; preds = %oracle_resize_active
  ret ptr null

oracle_bytes:                                     ; preds = %oracle_byte, %copied
  %oracle_index = phi i64 [ 0, %copied ], [ %oracle_next, %oracle_byte ]
  %oracle_more = icmp ult i64 %oracle_index, %oracle_copy_bytes
  br i1 %oracle_more, label %oracle_byte, label %oracle_bytes_done

oracle_byte:                                      ; preds = %oracle_bytes
  %oracle_copy_source = getelementptr i8, ptr %1, i64 %oracle_index
  %oracle_copy_byte = load i8, ptr %oracle_copy_source, align 1
  %oracle_copy_destination = getelementptr i8, ptr %oracle_replacement, i64 %oracle_index
  store i8 %oracle_copy_byte, ptr %oracle_copy_destination, align 1
  %oracle_next = add i64 %oracle_index, 1
  br label %oracle_bytes

oracle_bytes_done:                                ; preds = %oracle_bytes
  call void @buk_oracle_retire_v1(ptr %1)
  ret ptr %oracle_replacement
}

define ptr @buk_oracle_region_enter_v1(i64 %0) {
entry:
  %oracle_heap = call ptr @GetProcessHeap()
  %oracle_region = call ptr @buk_oracle_allocate_v1(ptr %oracle_heap, i64 %0)
  %oracle_region_reserved = icmp ne ptr %oracle_region, null
  br i1 %oracle_region_reserved, label %oracle_region_ready, label %oracle_violation

oracle_region_ready:                              ; preds = %entry
  ret ptr %oracle_region

oracle_violation:                                 ; preds = %entry
  call void @buk_oracle_violation_v1()
  unreachable
}

define void @buk_oracle_sweep_v1() {
entry:
  %oracle_head = load atomic ptr, ptr @buk_oracle_quarantine_v1 seq_cst, align 8
  br label %sweep

sweep:                                            ; preds = %next, %entry
  %oracle_node = phi ptr [ %oracle_head, %entry ], [ %oracle_metadata13, %next ]
  %oracle_node_present = icmp ne ptr %oracle_node, null
  br i1 %oracle_node_present, label %inspect, label %complete

inspect:                                          ; preds = %sweep
  %oracle_field = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_node, i32 0, i32 1
  %oracle_metadata = load ptr, ptr %oracle_field, align 8
  %oracle_field1 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_node, i32 0, i32 2
  %oracle_metadata2 = load i64, ptr %oracle_field1, align 8
  %oracle_field3 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_node, i32 0, i32 3
  %oracle_metadata4 = load atomic i64, ptr %oracle_field3 seq_cst, align 8
  br label %guards

guards:                                           ; preds = %inspect
  %oracle_guard = getelementptr i8, ptr %oracle_node, i64 48
  %oracle_guard_value = load volatile i64, ptr %oracle_guard, align 8
  %oracle_guard_intact = icmp eq i64 %oracle_guard_value, -4982089500409860083
  br i1 %oracle_guard_intact, label %oracle_guard_valid, label %oracle_violation

payload:                                          ; preds = %oracle_tail_valid
  %oracle_retired = icmp eq i64 %oracle_metadata4, 1
  br i1 %oracle_retired, label %poisoned, label %next

poisoned:                                         ; preds = %payload
  br label %oracle_bytes

next:                                             ; preds = %oracle_bytes_done, %payload
  %oracle_field12 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_node, i32 0, i32 0
  %oracle_metadata13 = load ptr, ptr %oracle_field12, align 8
  br label %sweep

complete:                                         ; preds = %sweep
  ret void

oracle_guard_valid:                               ; preds = %guards
  %oracle_guard5 = getelementptr i8, ptr %oracle_node, i64 56
  %oracle_guard_value6 = load volatile i64, ptr %oracle_guard5, align 8
  %oracle_guard_intact7 = icmp eq i64 %oracle_guard_value6, -4982089500409860083
  br i1 %oracle_guard_intact7, label %oracle_guard_valid8, label %oracle_violation9

oracle_violation:                                 ; preds = %guards
  call void @buk_oracle_violation_v1()
  unreachable

oracle_guard_valid8:                              ; preds = %oracle_guard_valid
  %oracle_tail = getelementptr i8, ptr %oracle_metadata, i64 %oracle_metadata2
  %oracle_tail_value = load volatile i64, ptr %oracle_tail, align 1
  %oracle_tail_intact = icmp eq i64 %oracle_tail_value, -4982089500409860083
  br i1 %oracle_tail_intact, label %oracle_tail_valid, label %oracle_violation10

oracle_violation9:                                ; preds = %oracle_guard_valid
  call void @buk_oracle_violation_v1()
  unreachable

oracle_tail_valid:                                ; preds = %oracle_guard_valid8
  br label %payload

oracle_violation10:                               ; preds = %oracle_guard_valid8
  call void @buk_oracle_violation_v1()
  unreachable

oracle_bytes:                                     ; preds = %oracle_poison_valid, %poisoned
  %oracle_index = phi i64 [ 0, %poisoned ], [ %oracle_next, %oracle_poison_valid ]
  %oracle_more = icmp ult i64 %oracle_index, %oracle_metadata2
  br i1 %oracle_more, label %oracle_byte, label %oracle_bytes_done

oracle_byte:                                      ; preds = %oracle_bytes
  %oracle_poison_byte = getelementptr i8, ptr %oracle_metadata, i64 %oracle_index
  %oracle_poison_value = load volatile i8, ptr %oracle_poison_byte, align 1
  %oracle_poison_intact = icmp eq i8 %oracle_poison_value, -35
  br i1 %oracle_poison_intact, label %oracle_poison_valid, label %oracle_violation11

oracle_bytes_done:                                ; preds = %oracle_bytes
  br label %next

oracle_poison_valid:                              ; preds = %oracle_byte
  %oracle_next = add i64 %oracle_index, 1
  br label %oracle_bytes

oracle_violation11:                               ; preds = %oracle_byte
  call void @buk_oracle_violation_v1()
  unreachable
}

define void @buk_oracle_violation_v1() {
entry:
  %stderr_handle = call ptr @GetStdHandle(i32 -12)
  %stderr_written = alloca i32, align 4
  %stderr_write = call i32 @WriteFile(ptr %stderr_handle, ptr @__buk_oracle_violation_message, i32 32, ptr %stderr_written, ptr null)
  call void @ExitProcess(i32 125)
  unreachable
}

define ptr @buk_oracle_find_v1(ptr %0) {
entry:
  %oracle_head = load atomic ptr, ptr @buk_oracle_quarantine_v1 seq_cst, align 8
  br label %find

find:                                             ; preds = %next, %entry
  %oracle_node = phi ptr [ %oracle_head, %entry ], [ %oracle_metadata2, %next ]
  %oracle_node_present = icmp ne ptr %oracle_node, null
  br i1 %oracle_node_present, label %inspect, label %missing

inspect:                                          ; preds = %find
  %oracle_field = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_node, i32 0, i32 1
  %oracle_metadata = load ptr, ptr %oracle_field, align 8
  %oracle_pointer_matches = icmp eq ptr %oracle_metadata, %0
  br i1 %oracle_pointer_matches, label %found, label %next

next:                                             ; preds = %inspect
  %oracle_field1 = getelementptr inbounds nuw { ptr, ptr, i64, i64, ptr }, ptr %oracle_node, i32 0, i32 0
  %oracle_metadata2 = load ptr, ptr %oracle_field1, align 8
  br label %find

found:                                            ; preds = %inspect
  ret ptr %oracle_node

missing:                                          ; preds = %find
  ret ptr null
}

declare ptr @GetStdHandle(i32)

declare i32 @WriteFile(ptr, ptr, i32, ptr, ptr)

define private ptr @buk_system_allocator_allocate(i64 %0, i64 %1, i64 %2) {
entry:
  %system_allocate_context = inttoptr i64 %0 to ptr
  %system_allocate_heap_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_allocate_context, i32 0, i32 0
  %system_allocate_heap = load ptr, ptr %system_allocate_heap_address, align 8
  %system_allocate_outstanding_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_allocate_context, i32 0, i32 1
  %system_allocate_backing = call ptr @buk_oracle_allocate_v1(ptr %system_allocate_heap, i64 %1)
  %system_allocate_succeeded = icmp ne ptr %system_allocate_backing, null
  br i1 %system_allocate_succeeded, label %counted, label %rejected

counted:                                          ; preds = %entry
  %system_allocate_allocator_outstanding = load i64, ptr %system_allocate_outstanding_address, align 8
  %system_allocate_allocator_outstanding_checked = call { i64, i1 } @llvm.uadd.with.overflow.i64(i64 %system_allocate_allocator_outstanding, i64 1)
  %system_allocate_allocator_outstanding_value = extractvalue { i64, i1 } %system_allocate_allocator_outstanding_checked, 0
  %system_allocate_allocator_outstanding_overflow = extractvalue { i64, i1 } %system_allocate_allocator_outstanding_checked, 1
  br i1 %system_allocate_allocator_outstanding_overflow, label %system_allocate_allocator_overflow, label %system_allocate_allocator_incremented

rejected:                                         ; preds = %entry
  ret ptr %system_allocate_backing

system_allocate_allocator_incremented:            ; preds = %counted
  store i64 %system_allocate_allocator_outstanding_value, ptr %system_allocate_outstanding_address, align 8
  ret ptr %system_allocate_backing

system_allocate_allocator_overflow:               ; preds = %counted
  call void @buk.trap()
  unreachable
}

define private ptr @buk_system_allocator_resize(i64 %0, ptr %1, i64 %2, i64 %3, i64 %4) {
entry:
  %system_resize_context = inttoptr i64 %0 to ptr
  %system_resize_heap_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_resize_context, i32 0, i32 0
  %system_resize_heap = load ptr, ptr %system_resize_heap_address, align 8
  %system_resize_outstanding_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_resize_context, i32 0, i32 1
  %system_resize_has_backing = icmp ne ptr %1, null
  br i1 %system_resize_has_backing, label %existing, label %missing

existing:                                         ; preds = %entry
  %system_resize_backing = call ptr @buk_oracle_resize_v1(ptr %system_resize_heap, ptr %1, i64 %3)
  ret ptr %system_resize_backing

missing:                                          ; preds = %entry
  %system_resize_allocated = call ptr @buk_oracle_allocate_v1(ptr %system_resize_heap, i64 %3)
  %system_resize_allocate_succeeded = icmp ne ptr %system_resize_allocated, null
  br i1 %system_resize_allocate_succeeded, label %allocated, label %rejected

allocated:                                        ; preds = %missing
  %system_resize_allocate_allocator_outstanding = load i64, ptr %system_resize_outstanding_address, align 8
  %system_resize_allocate_allocator_outstanding_checked = call { i64, i1 } @llvm.uadd.with.overflow.i64(i64 %system_resize_allocate_allocator_outstanding, i64 1)
  %system_resize_allocate_allocator_outstanding_value = extractvalue { i64, i1 } %system_resize_allocate_allocator_outstanding_checked, 0
  %system_resize_allocate_allocator_outstanding_overflow = extractvalue { i64, i1 } %system_resize_allocate_allocator_outstanding_checked, 1
  br i1 %system_resize_allocate_allocator_outstanding_overflow, label %system_resize_allocate_allocator_overflow, label %system_resize_allocate_allocator_incremented

rejected:                                         ; preds = %missing
  ret ptr %system_resize_allocated

system_resize_allocate_allocator_incremented:     ; preds = %allocated
  store i64 %system_resize_allocate_allocator_outstanding_value, ptr %system_resize_outstanding_address, align 8
  ret ptr %system_resize_allocated

system_resize_allocate_allocator_overflow:        ; preds = %allocated
  call void @buk.trap()
  unreachable
}

define private i1 @buk_system_allocator_reclaim(i64 %0, ptr %1) {
entry:
  %system_reclaim_context = inttoptr i64 %0 to ptr
  %system_reclaim_heap_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_reclaim_context, i32 0, i32 0
  %system_reclaim_heap = load ptr, ptr %system_reclaim_heap_address, align 8
  %system_reclaim_outstanding_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_reclaim_context, i32 0, i32 1
  %system_reclaim_allocator_outstanding = load i64, ptr %system_reclaim_outstanding_address, align 8
  %system_reclaim_allocator_has_outstanding = icmp ne i64 %system_reclaim_allocator_outstanding, 0
  br i1 %system_reclaim_allocator_has_outstanding, label %system_reclaim_allocator_counted, label %system_reclaim_allocator_unbalanced

system_reclaim_allocator_counted:                 ; preds = %entry
  call void @buk_oracle_retire_v1(ptr %1)
  %system_reclaim_allocator_outstanding_next = sub i64 %system_reclaim_allocator_outstanding, 1
  store i64 %system_reclaim_allocator_outstanding_next, ptr %system_reclaim_outstanding_address, align 8
  ret i1 true

system_reclaim_allocator_unbalanced:              ; preds = %entry
  call void @buk.trap()
  unreachable
}

define private ptr @buk_scratch_allocator_allocate(i64 %0, i64 %1, i64 %2) {
entry:
  %scratch_context = inttoptr i64 %0 to ptr
  %scratch_base_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_context, i32 0, i32 0
  %scratch_capacity_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_context, i32 0, i32 1
  %scratch_cursor_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_context, i32 0, i32 2
  %scratch_capacity = load i64, ptr %scratch_capacity_address, align 8
  %scratch_cursor = load i64, ptr %scratch_cursor_address, align 8
  %scratch_alignment_mask = sub i64 %2, 1
  %scratch_alignment_sum = add i64 %scratch_cursor, %scratch_alignment_mask
  %scratch_alignment_inverse = xor i64 %scratch_alignment_mask, -1
  %scratch_aligned_cursor = and i64 %scratch_alignment_sum, %scratch_alignment_inverse
  %scratch_finish = add i64 %scratch_aligned_cursor, %1
  %scratch_alignment_present = icmp ne i64 %2, 0
  %scratch_alignment_power_bits = and i64 %2, %scratch_alignment_mask
  %scratch_alignment_power = icmp eq i64 %scratch_alignment_power_bits, 0
  %scratch_alignment_valid = and i1 %scratch_alignment_present, %scratch_alignment_power
  %scratch_alignment_no_overflow = icmp uge i64 %scratch_aligned_cursor, %scratch_cursor
  %scratch_size_no_overflow = icmp uge i64 %scratch_finish, %scratch_aligned_cursor
  %scratch_capacity_fits = icmp ule i64 %scratch_finish, %scratch_capacity
  %scratch_range_valid = and i1 %scratch_size_no_overflow, %scratch_capacity_fits
  %scratch_allocation_fits = and i1 %scratch_alignment_no_overflow, %scratch_range_valid
  %scratch_request_valid = and i1 %scratch_alignment_valid, %scratch_allocation_fits
  br i1 %scratch_request_valid, label %accepted, label %rejected

accepted:                                         ; preds = %entry
  store i64 %scratch_finish, ptr %scratch_cursor_address, align 8
  %scratch_base = load ptr, ptr %scratch_base_address, align 8
  %scratch_child_backing = call ptr @buk_oracle_region_child_v1(ptr %scratch_base, i64 %1)
  ret ptr %scratch_child_backing

rejected:                                         ; preds = %entry
  ret ptr null
}

define private ptr @buk_scratch_allocator_resize(i64 %0, ptr %1, i64 %2, i64 %3, i64 %4) {
entry:
  %scratch_resize_reuses = icmp ule i64 %3, %2
  br i1 %scratch_resize_reuses, label %reuse, label %replace

reuse:                                            ; preds = %entry
  %scratch_moved_backing = call ptr @buk_oracle_resize_v1(ptr null, ptr %1, i64 %3)
  ret ptr %scratch_moved_backing

replace:                                          ; preds = %entry
  %scratch_resize_backing = call ptr @buk_scratch_allocator_allocate(i64 %0, i64 %3, i64 %4)
  %scratch_resize_succeeded = icmp ne ptr %scratch_resize_backing, null
  br i1 %scratch_resize_succeeded, label %copy, label %failed

copy:                                             ; preds = %copy_body, %replace
  %scratch_copy_index = phi i64 [ 0, %replace ], [ %scratch_copy_next, %copy_body ]
  %scratch_copy_more = icmp ult i64 %scratch_copy_index, %2
  br i1 %scratch_copy_more, label %copy_body, label %copy_done

failed:                                           ; preds = %replace
  ret ptr null

copy_body:                                        ; preds = %copy
  %scratch_copy_source = getelementptr inbounds i8, ptr %1, i64 %scratch_copy_index
  %scratch_copy_destination = getelementptr inbounds i8, ptr %scratch_resize_backing, i64 %scratch_copy_index
  %scratch_copy_byte = load i8, ptr %scratch_copy_source, align 1
  store i8 %scratch_copy_byte, ptr %scratch_copy_destination, align 1
  %scratch_copy_next = add i64 %scratch_copy_index, 1
  br label %copy

copy_done:                                        ; preds = %copy
  call void @buk_oracle_retire_v1(ptr %1)
  ret ptr %scratch_resize_backing
}

define private i1 @buk_scratch_allocator_reclaim(i64 %0, ptr %1) {
entry:
  ret i1 true
}

; Function Attrs: nocallback nofree nosync nounwind speculatable willreturn memory(none)
declare { i64, i1 } @llvm.uadd.with.overflow.i64(i64, i64) #0

define private i1 @buk_runtime_program_enqueue(ptr %0, ptr %1) {
block_0:
  %runtime_program_header_field = getelementptr inbounds nuw %buk_async_frame_header, ptr %1, i32 0, i32 13
  %runtime_program_load = load i8, ptr %runtime_program_header_field, align 1
  %runtime_program_not_equal = icmp ne i8 %runtime_program_load, 0
  br i1 %runtime_program_not_equal, label %block_1, label %block_2

block_1:                                          ; preds = %block_0
  ret i1 true

block_2:                                          ; preds = %block_0
  %runtime_program_scheduler_field = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 7
  %runtime_program_load1 = load i64, ptr %runtime_program_scheduler_field, align 8
  %runtime_program_scheduler_field2 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 4
  %runtime_program_load3 = load i64, ptr %runtime_program_scheduler_field2, align 8
  %runtime_program_less = icmp ult i64 %runtime_program_load1, %runtime_program_load3
  br i1 %runtime_program_less, label %block_3, label %block_4

block_3:                                          ; preds = %block_2
  %runtime_program_header_field4 = getelementptr inbounds nuw %buk_async_frame_header, ptr %1, i32 0, i32 13
  store i8 1, ptr %runtime_program_header_field4, align 1
  %runtime_program_scheduler_field5 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 6
  %runtime_program_load6 = load i64, ptr %runtime_program_scheduler_field5, align 8
  %runtime_program_scheduler_field7 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 3
  %runtime_program_load8 = load ptr, ptr %runtime_program_scheduler_field7, align 8
  %runtime_program_pointer_word = ptrtoint ptr %1 to i64
  %runtime_program_queue_element = getelementptr inbounds i64, ptr %runtime_program_load8, i64 %runtime_program_load6
  store i64 %runtime_program_pointer_word, ptr %runtime_program_queue_element, align 8
  %runtime_program_add = add i64 %runtime_program_load6, 1
  %runtime_program_remainder = urem i64 %runtime_program_add, %runtime_program_load3
  %runtime_program_scheduler_field9 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 6
  store i64 %runtime_program_remainder, ptr %runtime_program_scheduler_field9, align 8
  %runtime_program_add10 = add i64 %runtime_program_load1, 1
  %runtime_program_scheduler_field11 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 7
  store i64 %runtime_program_add10, ptr %runtime_program_scheduler_field11, align 8
  ret i1 true

block_4:                                          ; preds = %block_2
  call void @buk.trap()
  unreachable
}

define private ptr @buk_runtime_program_allocate_frame(ptr %0) {
block_0:
  %runtime_program_scheduler_field = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 1
  %runtime_program_load = load i64, ptr %runtime_program_scheduler_field, align 8
  %runtime_program_scheduler_field1 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 11
  %runtime_program_load2 = load i64, ptr %runtime_program_scheduler_field1, align 8
  %runtime_program_less = icmp ult i64 %runtime_program_load2, %runtime_program_load
  br i1 %runtime_program_less, label %block_1, label %block_3

block_1:                                          ; preds = %block_0
  %runtime_program_scheduler_field3 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 0
  %runtime_program_load4 = load ptr, ptr %runtime_program_scheduler_field3, align 8
  %runtime_program_scheduler_field5 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 2
  %runtime_program_load6 = load i64, ptr %runtime_program_scheduler_field5, align 8
  %runtime_program_frame_offset = mul i64 %runtime_program_load2, %runtime_program_load6
  %runtime_program_frame_slot = getelementptr inbounds i8, ptr %runtime_program_load4, i64 %runtime_program_frame_offset
  %runtime_program_free_link = getelementptr inbounds i8, ptr %runtime_program_frame_slot, i64 8
  %runtime_program_load7 = load i64, ptr %runtime_program_free_link, align 8
  %runtime_program_less_equal = icmp ule i64 %runtime_program_load7, %runtime_program_load
  br i1 %runtime_program_less_equal, label %block_2, label %block_4

block_2:                                          ; preds = %block_1
  %runtime_program_scheduler_field8 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 11
  store i64 %runtime_program_load7, ptr %runtime_program_scheduler_field8, align 8
  %runtime_program_header_field = getelementptr inbounds nuw %buk_async_frame_header, ptr %runtime_program_frame_slot, i32 0, i32 0
  store i8 1, ptr %runtime_program_header_field, align 1
  ret ptr %runtime_program_frame_slot

block_3:                                          ; preds = %block_0
  ret ptr null

block_4:                                          ; preds = %block_1
  call void @buk.trap()
  unreachable
}

define private void @buk_runtime_program_release_frame(ptr %0, ptr %1) {
block_0:
  %runtime_program_scheduler_field = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 0
  %runtime_program_load = load ptr, ptr %runtime_program_scheduler_field, align 8
  %runtime_program_scheduler_field1 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 2
  %runtime_program_load2 = load i64, ptr %runtime_program_scheduler_field1, align 8
  %runtime_program_scheduler_field3 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 1
  %runtime_program_load4 = load i64, ptr %runtime_program_scheduler_field3, align 8
  %runtime_program_not_equal = icmp ne i64 %runtime_program_load2, 0
  br i1 %runtime_program_not_equal, label %block_1, label %block_4

block_1:                                          ; preds = %block_0
  %runtime_program_pointer_word = ptrtoint ptr %1 to i64
  %runtime_program_pointer_word5 = ptrtoint ptr %runtime_program_load to i64
  %runtime_program_subtract = sub i64 %runtime_program_pointer_word, %runtime_program_pointer_word5
  %runtime_program_multiply = mul i64 %runtime_program_load4, %runtime_program_load2
  %runtime_program_less_equal = icmp ule i64 %runtime_program_pointer_word5, %runtime_program_pointer_word
  %runtime_program_less = icmp ult i64 %runtime_program_subtract, %runtime_program_multiply
  %runtime_program_and = and i1 %runtime_program_less_equal, %runtime_program_less
  %runtime_program_remainder = urem i64 %runtime_program_subtract, %runtime_program_load2
  %runtime_program_equal = icmp eq i64 %runtime_program_remainder, 0
  %runtime_program_and6 = and i1 %runtime_program_and, %runtime_program_equal
  br i1 %runtime_program_and6, label %block_2, label %block_4

block_2:                                          ; preds = %block_1
  %runtime_program_header_field = getelementptr inbounds nuw %buk_async_frame_header, ptr %1, i32 0, i32 0
  %runtime_program_load7 = load i8, ptr %runtime_program_header_field, align 1
  %runtime_program_equal8 = icmp eq i8 %runtime_program_load7, 1
  br i1 %runtime_program_equal8, label %block_3, label %block_4

block_3:                                          ; preds = %block_2
  %runtime_program_divide = udiv i64 %runtime_program_subtract, %runtime_program_load2
  %runtime_program_scheduler_field9 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 11
  %runtime_program_load10 = load i64, ptr %runtime_program_scheduler_field9, align 8
  %runtime_program_header_field11 = getelementptr inbounds nuw %buk_async_frame_header, ptr %1, i32 0, i32 0
  store i8 0, ptr %runtime_program_header_field11, align 1
  %runtime_program_free_link = getelementptr inbounds i8, ptr %1, i64 8
  store i64 %runtime_program_load10, ptr %runtime_program_free_link, align 8
  %runtime_program_scheduler_field12 = getelementptr inbounds nuw %buk_async_scheduler, ptr %0, i32 0, i32 11
  store i64 %runtime_program_divide, ptr %runtime_program_scheduler_field12, align 8
  ret void

block_4:                                          ; preds = %block_2, %block_1, %block_0
  call void @buk.trap()
  unreachable
}

define private void @buk_async_request_cancel(ptr %0, ptr %1) {
entry:
  br label %walk

walk:                                             ; preds = %descend, %entry
  %cancel_frame = phi ptr [ %1, %entry ], [ %cancel_active_child, %descend ]
  %cancel_requested_address = getelementptr inbounds nuw %buk_async_frame_header, ptr %cancel_frame, i32 0, i32 12
  %cancel_requested = load i8, ptr %cancel_requested_address, align 1
  %cancel_already_requested = icmp ne i8 %cancel_requested, 0
  br i1 %cancel_already_requested, label %done, label %mark

mark:                                             ; preds = %walk
  %cancel_requested_address1 = getelementptr inbounds nuw %buk_async_frame_header, ptr %cancel_frame, i32 0, i32 12
  store i8 1, ptr %cancel_requested_address1, align 1
  %cancel_active_child_address = getelementptr inbounds nuw %buk_async_frame_header, ptr %cancel_frame, i32 0, i32 10
  %cancel_active_child = load ptr, ptr %cancel_active_child_address, align 8
  %cancel_at_leaf = icmp eq ptr %cancel_active_child, null
  br i1 %cancel_at_leaf, label %leaf, label %descend

descend:                                          ; preds = %mark
  br label %walk

leaf:                                             ; preds = %mark
  %cancel_function_address = getelementptr inbounds nuw %buk_async_frame_header, ptr %cancel_frame, i32 0, i32 3
  %cancel_function = load ptr, ptr %cancel_function_address, align 8
  %cancel_resume_address = getelementptr inbounds nuw %buk_async_frame_header, ptr %cancel_frame, i32 0, i32 2
  store ptr %cancel_function, ptr %cancel_resume_address, align 8
  %cancel_enqueued = call i1 @buk_runtime_program_enqueue(ptr %0, ptr %cancel_frame)
  br label %done

done:                                             ; preds = %leaf, %walk
  ret void
}

define private i8 @__buk_9f86d081_7f4866a63bb61dc1e3c97bc32b8afd89d04262729b354f967170d0954b3dcc71(%buk_type_139 %0) {
bb0:
  %local_1 = alloca %buk_type_139, align 8
  store %buk_type_139 %0, ptr %local_1, align 8
  %local_6 = alloca %buk_type_139, align 8
  %local_3 = alloca %buk_type_146, align 8
  %local_4 = alloca i8, align 1
  %local_5 = alloca i8, align 1
  %local_2 = alloca ptr, align 8
  %load_1 = load %buk_type_139, ptr %local_1, align 8
  store %buk_type_139 %load_1, ptr %local_6, align 8
  %load_6 = load %buk_type_139, ptr %local_6, align 8
  %span_address = extractvalue %buk_type_139 %load_6, 0
  %span_count = extractvalue %buk_type_139 %load_6, 1
  %span_element = getelementptr i8, ptr %span_address, i64 0
  %span_some = insertvalue %buk_type_146 { i32 1, ptr undef }, ptr %span_element, 1
  %span_in_bounds = icmp ult i64 0, %span_count
  %span_checked = select i1 %span_in_bounds, %buk_type_146 %span_some, %buk_type_146 { i32 0, ptr undef }
  store %buk_type_146 %span_checked, ptr %local_3, align 8
  %load_3 = load %buk_type_146, ptr %local_3, align 8
  %tag = extractvalue %buk_type_146 %load_3, 0
  %case = icmp eq i32 %tag, 0
  br i1 %case, label %bb5, label %bb3

bb1:                                              ; preds = %bb6, %bb2
  %load_4 = load i8, ptr %local_4, align 1
  store i8 %load_4, ptr %local_5, align 1
  %load_5 = load i8, ptr %local_5, align 1
  ret i8 %load_5

bb2:                                              ; preds = %bb4
  store i8 9, ptr %local_4, align 1
  br label %bb1

bb3:                                              ; preds = %bb0
  %load_31 = load %buk_type_146, ptr %local_3, align 8
  %tag2 = extractvalue %buk_type_146 %load_31, 0
  %case3 = icmp eq i32 %tag2, 1
  br i1 %case3, label %bb9, label %bb7

bb4:                                              ; preds = %bb5
  br label %bb2

bb5:                                              ; preds = %bb0
  br label %bb4

bb6:                                              ; preds = %bb8
  %load_2 = load ptr, ptr %local_2, align 8
  %view_read = load i8, ptr %load_2, align 1
  store i8 %view_read, ptr %local_4, align 1
  br label %bb1

bb7:                                              ; preds = %bb3
  unreachable

bb8:                                              ; preds = %bb9
  %load_34 = load %buk_type_146, ptr %local_3, align 8
  %payload = extractvalue %buk_type_146 %load_34, 1
  store ptr %payload, ptr %local_2, align 8
  br label %bb6

bb9:                                              ; preds = %bb3
  br label %bb8
}

define private %buk_exit_279 @__buk_9f86d081_4bb8f0313329dde2369a07aeda9909d7a5d1e97d1b0f7ffdf450e8c628a9d3f3(ptr %0) {
bb0:
  %local_5 = alloca %buk_unit, align 8
  %local_2 = alloca %buk_type_144, align 8
  %local_3 = alloca %buk_type_144, align 8
  %local_6 = alloca %buk_unit, align 8
  %invoke_success_0 = alloca %buk_unit, align 8
  %invoke_failure_0 = alloca i32, align 4
  %checked_success_3 = alloca %buk_unit, align 8
  %list_reserve_owner = load %buk_type_140, ptr %0, align 8
  %list_reserve_cursor = extractvalue %buk_type_140 %list_reserve_owner, 6
  %list_reserve_count = extractvalue %buk_type_140 %list_reserve_owner, 1
  %list_reserve_end = add i64 %list_reserve_cursor, %list_reserve_count
  %list_reserve_capacity = extractvalue %buk_type_140 %list_reserve_owner, 2
  %list_reserve_required = add i64 %list_reserve_end, 1
  %list_reserve_count_overflow = icmp ult i64 %list_reserve_required, %list_reserve_end
  %list_reserve_enough = icmp uge i64 %list_reserve_capacity, %list_reserve_required
  br i1 %list_reserve_count_overflow, label %list_reserve_failed, label %list_reserve_complete

bb1:                                              ; preds = %bb4
  %load_2 = load %buk_type_144, ptr %local_2, align 4
  store %buk_type_144 %load_2, ptr %local_3, align 4
  br label %bb10

bb2:                                              ; preds = %bb5
  %load_5 = load %buk_unit, ptr %local_5, align 1
  store %buk_unit zeroinitializer, ptr %local_6, align 1
  %load_6 = load %buk_unit, ptr %local_6, align 1
  %success = insertvalue %buk_exit_279 { i1 false, %buk_unit undef }, %buk_unit %load_6, 1
  ret %buk_exit_279 %success

bb3:                                              ; preds = %list_reserve_resized_ok, %list_reserve_no_growth
  %list_add_owner = load %buk_type_140, ptr %0, align 8
  %list_add_count = extractvalue %buk_type_140 %list_add_owner, 1
  %list_add_cursor = extractvalue %buk_type_140 %list_add_owner, 6
  %list_add_count2 = extractvalue %buk_type_140 %list_add_owner, 1
  %list_add_end = add i64 %list_add_cursor, %list_add_count2
  %list_add_capacity = extractvalue %buk_type_140 %list_add_owner, 2
  %list_add_reserved = icmp ult i64 %list_add_end, %list_add_capacity
  br i1 %list_add_reserved, label %list_add_in_bounds, label %list_add_overflow

bb4:                                              ; preds = %list_reserve_failed
  %invoke_failure = load i32, ptr %invoke_failure_0, align 4
  %field = insertvalue %buk_type_144 { i8 7, i32 undef }, i32 %invoke_failure, 1
  store %buk_type_144 %field, ptr %local_2, align 4
  br label %bb1

bb5:                                              ; preds = %list_add_in_bounds
  store %buk_unit zeroinitializer, ptr %local_5, align 1
  br label %bb2

bb6:                                              ; preds = %list_add_discharge, %list_add_overflow
  ret %buk_exit_279 { i1 true, %buk_unit undef }

bb8:                                              ; preds = %bb10
  call void @buk.trap()
  unreachable

bb10:                                             ; preds = %bb1
  br label %bb8

list_reserve_complete:                            ; preds = %bb0
  br i1 %list_reserve_enough, label %list_reserve_no_growth, label %list_reserve_grow

list_reserve_grow:                                ; preds = %list_reserve_complete
  %list_reserve_can_double = icmp ule i64 %list_reserve_capacity, 9223372036854775807
  %list_reserve_doubled = mul i64 %list_reserve_capacity, 2
  %list_reserve_growth = select i1 %list_reserve_can_double, i64 %list_reserve_doubled, i64 %list_reserve_required
  %list_reserve_use_growth = icmp ugt i64 %list_reserve_growth, %list_reserve_required
  %list_reserve_capacity1 = select i1 %list_reserve_use_growth, i64 %list_reserve_growth, i64 %list_reserve_required
  %list_reserve_bytes_overflow = icmp ugt i64 %list_reserve_capacity1, -1
  br i1 %list_reserve_bytes_overflow, label %list_reserve_failed, label %list_reserve_resize

list_reserve_failed:                              ; preds = %list_reserve_allocator_operation_present, %list_reserve_grow, %bb0
  store i32 1, ptr %invoke_failure_0, align 4
  br label %bb4

list_reserve_no_growth:                           ; preds = %list_reserve_complete
  store %buk_unit undef, ptr %invoke_success_0, align 1
  br label %bb3

list_reserve_resize:                              ; preds = %list_reserve_grow
  %list_reserve_provider = extractvalue %buk_type_140 %list_reserve_owner, 3
  %list_reserve_context = extractvalue %buk_type_140 %list_reserve_owner, 4
  %list_reserve_backing = extractvalue %buk_type_140 %list_reserve_owner, 0
  %list_existing_bytes = mul i64 %list_reserve_capacity, 1
  %list_reserve_bytes = mul i64 %list_reserve_capacity1, 1
  %list_reserve_allocator_provider_present = icmp ne i64 %list_reserve_provider, 0
  %list_reserve_allocator_context_valid = icmp ne i64 %list_reserve_context, 0
  %list_reserve_allocator_valid = and i1 %list_reserve_allocator_provider_present, %list_reserve_allocator_context_valid
  br i1 %list_reserve_allocator_valid, label %list_reserve_allocator_authenticated, label %list_reserve_allocator_rejected

list_reserve_allocator_authenticated:             ; preds = %list_reserve_resize
  %list_reserve_allocator_provider = inttoptr i64 %list_reserve_provider to ptr
  %list_reserve_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %list_reserve_allocator_provider, i32 0, i32 0
  %list_reserve_allocator_abi = load i64, ptr %list_reserve_allocator_abi_address, align 8
  %list_reserve_allocator_abi_matches = icmp eq i64 %list_reserve_allocator_abi, 1
  br i1 %list_reserve_allocator_abi_matches, label %list_reserve_allocator_abi_valid, label %list_reserve_allocator_abi_invalid

list_reserve_allocator_rejected:                  ; preds = %list_reserve_resize
  call void @buk.trap()
  unreachable

list_reserve_allocator_abi_valid:                 ; preds = %list_reserve_allocator_authenticated
  %list_reserve_allocator_operation_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %list_reserve_allocator_provider, i32 0, i32 2
  %list_reserve_allocator_operation = load ptr, ptr %list_reserve_allocator_operation_address, align 8
  %list_reserve_allocator_operation_valid = icmp ne ptr %list_reserve_allocator_operation, null
  br i1 %list_reserve_allocator_operation_valid, label %list_reserve_allocator_operation_present, label %list_reserve_allocator_operation_missing

list_reserve_allocator_abi_invalid:               ; preds = %list_reserve_allocator_authenticated
  call void @buk.trap()
  unreachable

list_reserve_allocator_operation_present:         ; preds = %list_reserve_allocator_abi_valid
  %list_reserve_resized = call ptr %list_reserve_allocator_operation(i64 %list_reserve_context, ptr %list_reserve_backing, i64 %list_existing_bytes, i64 %list_reserve_bytes, i64 1)
  %list_reserve_succeeded = icmp ne ptr %list_reserve_resized, null
  br i1 %list_reserve_succeeded, label %list_reserve_resized_ok, label %list_reserve_failed

list_reserve_allocator_operation_missing:         ; preds = %list_reserve_allocator_abi_valid
  call void @buk.trap()
  unreachable

list_reserve_resized_ok:                          ; preds = %list_reserve_allocator_operation_present
  %list_reserve_backing_address = getelementptr inbounds nuw %buk_type_140, ptr %0, i32 0, i32 0
  store ptr %list_reserve_resized, ptr %list_reserve_backing_address, align 8
  %list_reserve_capacity_address = getelementptr inbounds nuw %buk_type_140, ptr %0, i32 0, i32 2
  store i64 %list_reserve_capacity1, ptr %list_reserve_capacity_address, align 8
  store %buk_unit undef, ptr %invoke_success_0, align 1
  br label %bb3

list_add_in_bounds:                               ; preds = %bb3
  %list_add_address = extractvalue %buk_type_140 %list_add_owner, 0
  %list_add_element = getelementptr i8, ptr %list_add_address, i64 %list_add_end
  store i8 7, ptr %list_add_element, align 1
  %list_add_next = add i64 %list_add_count, 1
  %list_add_count_address = getelementptr inbounds nuw %buk_type_140, ptr %0, i32 0, i32 1
  store i64 %list_add_next, ptr %list_add_count_address, align 8
  store %buk_unit zeroinitializer, ptr %checked_success_3, align 1
  br label %bb5

list_add_overflow:                                ; preds = %bb3
  %list_add_dispatch = extractvalue %buk_type_140 %list_add_owner, 5
  %list_add_trivial = icmp eq i64 %list_add_dispatch, 0
  br i1 %list_add_trivial, label %bb6, label %list_add_discharge

list_add_discharge:                               ; preds = %list_add_overflow
  %list_add_discharge_function = inttoptr i64 %list_add_dispatch to ptr
  %1 = call %buk_unit %list_add_discharge_function(i8 7)
  br label %bb6
}

define private %buk_exit_280 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d(%buk_captured_allocator %0) {
bb0:
  %local_1 = alloca %buk_captured_allocator, align 8
  store %buk_captured_allocator %0, ptr %local_1, align 8
  %local_5 = alloca %buk_type_140, align 8
  %local_2 = alloca i32, align 4
  %local_3 = alloca i32, align 4
  %local_6 = alloca %buk_type_140, align 8
  %local_7 = alloca %buk_type_147, align 8
  %local_8 = alloca %buk_type_139, align 8
  %local_10 = alloca %buk_type_147, align 8
  %local_11 = alloca i8, align 1
  %local_9 = alloca i32, align 4
  %invoke_success_0 = alloca %buk_type_140, align 8
  %invoke_failure_0 = alloca i32, align 4
  %checked_success_2 = alloca %buk_unit, align 8
  %invoke_success_9 = alloca %buk_unit, align 8
  %load_1 = load %buk_captured_allocator, ptr %local_1, align 8
  %allocate_provider = extractvalue %buk_captured_allocator %load_1, 0
  %allocate_context = extractvalue %buk_captured_allocator %load_1, 1
  br i1 false, label %box_allocation_failed, label %box_allocate

bb1:                                              ; preds = %bb4
  %load_2 = load i32, ptr %local_2, align 4
  store i32 %load_2, ptr %local_3, align 4
  br label %bb8

bb2:                                              ; preds = %bb3
  %load_5 = load %buk_type_140, ptr %local_5, align 8
  store %buk_type_140 %load_5, ptr %local_6, align 8
  %list_add_owner = load %buk_type_140, ptr %local_6, align 8
  %list_add_count = extractvalue %buk_type_140 %list_add_owner, 1
  %list_add_cursor = extractvalue %buk_type_140 %list_add_owner, 6
  %list_add_count1 = extractvalue %buk_type_140 %list_add_owner, 1
  %list_add_end = add i64 %list_add_cursor, %list_add_count1
  %list_add_capacity = extractvalue %buk_type_140 %list_add_owner, 2
  %list_add_reserved = icmp ult i64 %list_add_end, %list_add_capacity
  br i1 %list_add_reserved, label %list_add_in_bounds, label %list_add_overflow

bb3:                                              ; preds = %box_allocated
  %invoke_success = load %buk_type_140, ptr %invoke_success_0, align 8
  store %buk_type_140 %invoke_success, ptr %local_5, align 8
  br label %bb2

bb4:                                              ; preds = %box_allocation_failed
  %invoke_failure = load i32, ptr %invoke_failure_0, align 4
  store i32 %invoke_failure, ptr %local_2, align 4
  br label %bb1

bb6:                                              ; preds = %bb8
  call void @buk.trap()
  unreachable

bb8:                                              ; preds = %bb1
  br label %bb6

bb9:                                              ; preds = %list_add_in_bounds
  %invoke_success2 = load %buk_unit, ptr %checked_success_2, align 1
  store %buk_type_147 { ptr @__buk_helper_44022c70351559f353938fcf0f02fc0725412d1ff8cf43029932c5dd90065d54, ptr null, ptr null }, ptr %local_7, align 8
  %load_6 = load %buk_type_140, ptr %local_6, align 8
  %list_address_backing = extractvalue %buk_type_140 %load_6, 0
  %list_address_cursor = extractvalue %buk_type_140 %load_6, 6
  %list_address_live = getelementptr i8, ptr %list_address_backing, i64 %list_address_cursor
  %list_span_address = insertvalue %buk_type_139 undef, ptr %list_address_live, 0
  %list_count = extractvalue %buk_type_140 %load_6, 1
  %list_span_count = insertvalue %buk_type_139 %list_span_address, i64 %list_count, 1
  store %buk_type_139 %list_span_count, ptr %local_8, align 8
  %load_7 = load %buk_type_147, ptr %local_7, align 8
  store %buk_type_147 %load_7, ptr %local_10, align 8
  %load_10 = load %buk_type_147, ptr %local_10, align 8
  %callable_function = extractvalue %buk_type_147 %load_10, 0
  %callable_environment = extractvalue %buk_type_147 %load_10, 1
  %callable_invoke = call %buk_callable_exit_147 %callable_function(ptr %callable_environment, ptr %local_6)
  %callable_invoke_tag = extractvalue %buk_callable_exit_147 %callable_invoke, 0
  %callable_invoke_success = extractvalue %buk_callable_exit_147 %callable_invoke, 1
  store %buk_unit %callable_invoke_success, ptr %invoke_success_9, align 1
  %callable_succeeded = icmp eq i8 %callable_invoke_tag, 0
  br i1 %callable_succeeded, label %bb11, label %bb12

bb10:                                             ; preds = %list_add_discharge, %list_add_overflow
  %reclaim_owner = load %buk_type_140, ptr %local_6, align 8
  %reclaim_backing = extractvalue %buk_type_140 %reclaim_owner, 0
  %reclaim_count = extractvalue %buk_type_140 %reclaim_owner, 1
  %reclaim_cursor = extractvalue %buk_type_140 %reclaim_owner, 6
  %reclaim_provider = extractvalue %buk_type_140 %reclaim_owner, 3
  %reclaim_context = extractvalue %buk_type_140 %reclaim_owner, 4
  %reclaim_has_backing = icmp ne ptr %reclaim_backing, null
  br i1 %reclaim_has_backing, label %reclaim_allocated, label %reclaim_complete

bb11:                                             ; preds = %bb9
  %invoke_success3 = load %buk_unit, ptr %invoke_success_9, align 1
  %load_8 = load %buk_type_139, ptr %local_8, align 8
  %call = call i8 @__buk_9f86d081_7f4866a63bb61dc1e3c97bc32b8afd89d04262729b354f967170d0954b3dcc71(%buk_type_139 %load_8)
  store i8 %call, ptr %local_11, align 1
  %load_11 = load i8, ptr %local_11, align 1
  %call4 = call i32 @buk_19621c0743e7cb264b5ff82346408777(i8 %load_11)
  store i32 %call4, ptr %local_9, align 4
  %reclaim_owner5 = load %buk_type_140, ptr %local_6, align 8
  %reclaim_backing6 = extractvalue %buk_type_140 %reclaim_owner5, 0
  %reclaim_count7 = extractvalue %buk_type_140 %reclaim_owner5, 1
  %reclaim_cursor8 = extractvalue %buk_type_140 %reclaim_owner5, 6
  %reclaim_provider9 = extractvalue %buk_type_140 %reclaim_owner5, 3
  %reclaim_context10 = extractvalue %buk_type_140 %reclaim_owner5, 4
  %reclaim_has_backing13 = icmp ne ptr %reclaim_backing6, null
  br i1 %reclaim_has_backing13, label %reclaim_allocated11, label %reclaim_complete12

bb12:                                             ; preds = %bb9
  %reclaim_owner33 = load %buk_type_140, ptr %local_6, align 8
  %reclaim_backing34 = extractvalue %buk_type_140 %reclaim_owner33, 0
  %reclaim_count35 = extractvalue %buk_type_140 %reclaim_owner33, 1
  %reclaim_cursor36 = extractvalue %buk_type_140 %reclaim_owner33, 6
  %reclaim_provider37 = extractvalue %buk_type_140 %reclaim_owner33, 3
  %reclaim_context38 = extractvalue %buk_type_140 %reclaim_owner33, 4
  %reclaim_has_backing41 = icmp ne ptr %reclaim_backing34, null
  br i1 %reclaim_has_backing41, label %reclaim_allocated39, label %reclaim_complete40

box_allocate:                                     ; preds = %bb0
  %allocate_allocator_provider_present = icmp ne i64 %allocate_provider, 0
  %allocate_allocator_context_valid = icmp ne i64 %allocate_context, 0
  %allocate_allocator_valid = and i1 %allocate_allocator_provider_present, %allocate_allocator_context_valid
  br i1 %allocate_allocator_valid, label %allocate_allocator_authenticated, label %allocate_allocator_rejected

box_allocated:                                    ; preds = %allocate_allocator_operation_present
  %storage_backing_value = insertvalue %buk_type_140 undef, ptr %allocate_backing, 0
  %list_count_value = insertvalue %buk_type_140 %storage_backing_value, i64 0, 1
  %list_capacity_value = insertvalue %buk_type_140 %list_count_value, i64 1, 2
  %storage_provider_value = insertvalue %buk_type_140 %list_capacity_value, i64 %allocate_provider, 3
  %storage_context_value = insertvalue %buk_type_140 %storage_provider_value, i64 %allocate_context, 4
  %list_discharge_value = insertvalue %buk_type_140 %storage_context_value, i64 0, 5
  %list_cursor_value = insertvalue %buk_type_140 %list_discharge_value, i64 0, 6
  store %buk_type_140 %list_cursor_value, ptr %invoke_success_0, align 8
  br label %bb3

box_allocation_failed:                            ; preds = %allocate_allocator_operation_present, %bb0
  store i32 1, ptr %invoke_failure_0, align 4
  br label %bb4

allocate_allocator_authenticated:                 ; preds = %box_allocate
  %allocate_allocator_provider = inttoptr i64 %allocate_provider to ptr
  %allocate_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %allocate_allocator_provider, i32 0, i32 0
  %allocate_allocator_abi = load i64, ptr %allocate_allocator_abi_address, align 8
  %allocate_allocator_abi_matches = icmp eq i64 %allocate_allocator_abi, 1
  br i1 %allocate_allocator_abi_matches, label %allocate_allocator_abi_valid, label %allocate_allocator_abi_invalid

allocate_allocator_rejected:                      ; preds = %box_allocate
  call void @buk.trap()
  unreachable

allocate_allocator_abi_valid:                     ; preds = %allocate_allocator_authenticated
  %allocate_allocator_operation_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %allocate_allocator_provider, i32 0, i32 1
  %allocate_allocator_operation = load ptr, ptr %allocate_allocator_operation_address, align 8
  %allocate_allocator_operation_valid = icmp ne ptr %allocate_allocator_operation, null
  br i1 %allocate_allocator_operation_valid, label %allocate_allocator_operation_present, label %allocate_allocator_operation_missing

allocate_allocator_abi_invalid:                   ; preds = %allocate_allocator_authenticated
  call void @buk.trap()
  unreachable

allocate_allocator_operation_present:             ; preds = %allocate_allocator_abi_valid
  %allocate_backing = call ptr %allocate_allocator_operation(i64 %allocate_context, i64 1, i64 1)
  %box_allocation_succeeded = icmp ne ptr %allocate_backing, null
  br i1 %box_allocation_succeeded, label %box_allocated, label %box_allocation_failed

allocate_allocator_operation_missing:             ; preds = %allocate_allocator_abi_valid
  call void @buk.trap()
  unreachable

list_add_in_bounds:                               ; preds = %bb2
  %list_add_address = extractvalue %buk_type_140 %list_add_owner, 0
  %list_add_element = getelementptr i8, ptr %list_add_address, i64 %list_add_end
  store i8 42, ptr %list_add_element, align 1
  %list_add_next = add i64 %list_add_count, 1
  %list_add_count_address = getelementptr inbounds nuw %buk_type_140, ptr %local_6, i32 0, i32 1
  store i64 %list_add_next, ptr %list_add_count_address, align 8
  store %buk_unit zeroinitializer, ptr %checked_success_2, align 1
  br label %bb9

list_add_overflow:                                ; preds = %bb2
  %list_add_dispatch = extractvalue %buk_type_140 %list_add_owner, 5
  %list_add_trivial = icmp eq i64 %list_add_dispatch, 0
  br i1 %list_add_trivial, label %bb10, label %list_add_discharge

list_add_discharge:                               ; preds = %list_add_overflow
  %list_add_discharge_function = inttoptr i64 %list_add_dispatch to ptr
  %1 = call %buk_unit %list_add_discharge_function(i8 42)
  br label %bb10

reclaim_allocated:                                ; preds = %bb10
  %reclaim_allocator_provider_present = icmp ne i64 %reclaim_provider, 0
  %reclaim_allocator_context_valid = icmp ne i64 %reclaim_context, 0
  %reclaim_allocator_valid = and i1 %reclaim_allocator_provider_present, %reclaim_allocator_context_valid
  br i1 %reclaim_allocator_valid, label %reclaim_allocator_authenticated, label %reclaim_allocator_rejected

reclaim_complete:                                 ; preds = %reclaim_reclaim_complete, %bb10
  ret %buk_exit_280 { i1 true, i32 undef }

reclaim_allocator_authenticated:                  ; preds = %reclaim_allocated
  %reclaim_allocator_provider = inttoptr i64 %reclaim_provider to ptr
  %reclaim_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider, i32 0, i32 0
  %reclaim_allocator_abi = load i64, ptr %reclaim_allocator_abi_address, align 8
  %reclaim_allocator_abi_matches = icmp eq i64 %reclaim_allocator_abi, 1
  br i1 %reclaim_allocator_abi_matches, label %reclaim_allocator_abi_valid, label %reclaim_allocator_abi_invalid

reclaim_allocator_rejected:                       ; preds = %reclaim_allocated
  call void @buk.trap()
  unreachable

reclaim_allocator_abi_valid:                      ; preds = %reclaim_allocator_authenticated
  %reclaim_allocator_operation_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider, i32 0, i32 3
  %reclaim_allocator_operation = load ptr, ptr %reclaim_allocator_operation_address, align 8
  %reclaim_allocator_operation_valid = icmp ne ptr %reclaim_allocator_operation, null
  br i1 %reclaim_allocator_operation_valid, label %reclaim_allocator_operation_present, label %reclaim_allocator_operation_missing

reclaim_allocator_abi_invalid:                    ; preds = %reclaim_allocator_authenticated
  call void @buk.trap()
  unreachable

reclaim_allocator_operation_present:              ; preds = %reclaim_allocator_abi_valid
  %reclaim_reclaimed = call i1 %reclaim_allocator_operation(i64 %reclaim_context, ptr %reclaim_backing)
  br i1 %reclaim_reclaimed, label %reclaim_reclaim_complete, label %reclaim_reclaim_failed

reclaim_allocator_operation_missing:              ; preds = %reclaim_allocator_abi_valid
  call void @buk.trap()
  unreachable

reclaim_reclaim_complete:                         ; preds = %reclaim_allocator_operation_present
  br label %reclaim_complete

reclaim_reclaim_failed:                           ; preds = %reclaim_allocator_operation_present
  call void @buk.trap()
  unreachable

reclaim_allocated11:                              ; preds = %bb11
  %reclaim_allocator_provider_present16 = icmp ne i64 %reclaim_provider9, 0
  %reclaim_allocator_context_valid17 = icmp ne i64 %reclaim_context10, 0
  %reclaim_allocator_valid18 = and i1 %reclaim_allocator_provider_present16, %reclaim_allocator_context_valid17
  br i1 %reclaim_allocator_valid18, label %reclaim_allocator_authenticated14, label %reclaim_allocator_rejected15

reclaim_complete12:                               ; preds = %reclaim_reclaim_complete31, %bb11
  %load_9 = load i32, ptr %local_9, align 4
  %success = insertvalue %buk_exit_280 { i1 false, i32 undef }, i32 %load_9, 1
  ret %buk_exit_280 %success

reclaim_allocator_authenticated14:                ; preds = %reclaim_allocated11
  %reclaim_allocator_provider19 = inttoptr i64 %reclaim_provider9 to ptr
  %reclaim_allocator_abi_address20 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider19, i32 0, i32 0
  %reclaim_allocator_abi21 = load i64, ptr %reclaim_allocator_abi_address20, align 8
  %reclaim_allocator_abi_matches24 = icmp eq i64 %reclaim_allocator_abi21, 1
  br i1 %reclaim_allocator_abi_matches24, label %reclaim_allocator_abi_valid22, label %reclaim_allocator_abi_invalid23

reclaim_allocator_rejected15:                     ; preds = %reclaim_allocated11
  call void @buk.trap()
  unreachable

reclaim_allocator_abi_valid22:                    ; preds = %reclaim_allocator_authenticated14
  %reclaim_allocator_operation_address25 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider19, i32 0, i32 3
  %reclaim_allocator_operation26 = load ptr, ptr %reclaim_allocator_operation_address25, align 8
  %reclaim_allocator_operation_valid29 = icmp ne ptr %reclaim_allocator_operation26, null
  br i1 %reclaim_allocator_operation_valid29, label %reclaim_allocator_operation_present27, label %reclaim_allocator_operation_missing28

reclaim_allocator_abi_invalid23:                  ; preds = %reclaim_allocator_authenticated14
  call void @buk.trap()
  unreachable

reclaim_allocator_operation_present27:            ; preds = %reclaim_allocator_abi_valid22
  %reclaim_reclaimed30 = call i1 %reclaim_allocator_operation26(i64 %reclaim_context10, ptr %reclaim_backing6)
  br i1 %reclaim_reclaimed30, label %reclaim_reclaim_complete31, label %reclaim_reclaim_failed32

reclaim_allocator_operation_missing28:            ; preds = %reclaim_allocator_abi_valid22
  call void @buk.trap()
  unreachable

reclaim_reclaim_complete31:                       ; preds = %reclaim_allocator_operation_present27
  br label %reclaim_complete12

reclaim_reclaim_failed32:                         ; preds = %reclaim_allocator_operation_present27
  call void @buk.trap()
  unreachable

reclaim_allocated39:                              ; preds = %bb12
  %reclaim_allocator_provider_present44 = icmp ne i64 %reclaim_provider37, 0
  %reclaim_allocator_context_valid45 = icmp ne i64 %reclaim_context38, 0
  %reclaim_allocator_valid46 = and i1 %reclaim_allocator_provider_present44, %reclaim_allocator_context_valid45
  br i1 %reclaim_allocator_valid46, label %reclaim_allocator_authenticated42, label %reclaim_allocator_rejected43

reclaim_complete40:                               ; preds = %reclaim_reclaim_complete59, %bb12
  ret %buk_exit_280 { i1 true, i32 undef }

reclaim_allocator_authenticated42:                ; preds = %reclaim_allocated39
  %reclaim_allocator_provider47 = inttoptr i64 %reclaim_provider37 to ptr
  %reclaim_allocator_abi_address48 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider47, i32 0, i32 0
  %reclaim_allocator_abi49 = load i64, ptr %reclaim_allocator_abi_address48, align 8
  %reclaim_allocator_abi_matches52 = icmp eq i64 %reclaim_allocator_abi49, 1
  br i1 %reclaim_allocator_abi_matches52, label %reclaim_allocator_abi_valid50, label %reclaim_allocator_abi_invalid51

reclaim_allocator_rejected43:                     ; preds = %reclaim_allocated39
  call void @buk.trap()
  unreachable

reclaim_allocator_abi_valid50:                    ; preds = %reclaim_allocator_authenticated42
  %reclaim_allocator_operation_address53 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider47, i32 0, i32 3
  %reclaim_allocator_operation54 = load ptr, ptr %reclaim_allocator_operation_address53, align 8
  %reclaim_allocator_operation_valid57 = icmp ne ptr %reclaim_allocator_operation54, null
  br i1 %reclaim_allocator_operation_valid57, label %reclaim_allocator_operation_present55, label %reclaim_allocator_operation_missing56

reclaim_allocator_abi_invalid51:                  ; preds = %reclaim_allocator_authenticated42
  call void @buk.trap()
  unreachable

reclaim_allocator_operation_present55:            ; preds = %reclaim_allocator_abi_valid50
  %reclaim_reclaimed58 = call i1 %reclaim_allocator_operation54(i64 %reclaim_context38, ptr %reclaim_backing34)
  br i1 %reclaim_reclaimed58, label %reclaim_reclaim_complete59, label %reclaim_reclaim_failed60

reclaim_allocator_operation_missing56:            ; preds = %reclaim_allocator_abi_valid50
  call void @buk.trap()
  unreachable

reclaim_reclaim_complete59:                       ; preds = %reclaim_allocator_operation_present55
  br label %reclaim_complete40

reclaim_reclaim_failed60:                         ; preds = %reclaim_allocator_operation_present55
  call void @buk.trap()
  unreachable
}

declare i64 @buk_99827e2b6169e1c23efb74c1ba2a73c1(i64)

declare i64 @buk_e697f8ca012cc70bc75550e8c8372812(i8)

declare float @buk_814d8c621993e26986f3f5834c04da0e(i8)

declare i64 @buk_f30f3891d7817a919a2694d21ce1ae56(i32)

declare i1 @buk_338831888dbc3cb89de4b1d474a0f69a(i16, i16)

declare i32 @buk_612a908c221f263071aa639ea10555ac(i32, i32)

declare i64 @buk_df95f19d278cf3e1a1801ef640bfeac1(i16)

declare i8 @buk_68127e2fdd3a609d96b321b588901af4(i8)

declare i32 @buk_8abe38213421f416435eb5d6e20dbcbb(i32)

declare i64 @buk_fad72e3efe3e3787717c4c55613ac576(i64)

declare double @buk_7ecfdfdd718bc3e809bba843a5819b1e(float)

declare i64 @buk_e812ddf6bb71a0f995f661939cec6ad7(i16)

declare i64 @buk_c891fbf57a66b96c65de71a607e85396(i16)

declare i16 @buk_fee82272b19c7ec73441596dbe0e13a5(i16)

declare i32 @buk_39060484968abfcb76d094f37c0cf39d(i16, i16)

declare float @buk_679a0b6a9fca4970b8bae3f02b114b28(i16)

declare float @buk_08ad581093e0ee2185ae2153641f4f32(i8)

declare double @buk_a8367d0d9520f1e67d711a5813d1ea73(i16)

declare i64 @buk_014356f4ce1bf1884ff65630e78c6d81(i64)

declare i64 @buk_6fabc43c5c83692a633ee22d52118ff1(i32)

declare i16 @buk_8b50d041341778b53ccbd9fab74c74f6(i8)

declare i1 @buk_4f7cdff22985f419a95eade338d7aaa7(i64, i64)

declare i16 @buk_ff7f38c5413986ea523451a8ce8afff3(i8)

declare i32 @buk_a0e420a3f75176a581b27f18a3643fb0(i64, i64)

declare i64 @buk_e46128d37f15557f37285b8ffa4ec418(i32)

declare i16 @buk_69f46b0b5058c86f5852db0b97a9c849(i16)

declare i32 @buk_088898b94c454fc08487ae9aeab15eab(i32, i32)

declare float @buk_1914d46b63a1df2eb6654192ed7492e5(float)

declare i64 @buk_7186157b08c03f518bdbaa6d5e8366b6(i32)

declare i1 @buk_5d329821bcce61f47f370e1b97a8023b(i64, i64)

declare i8 @buk_ada044ad1779419c9240daa3a4fbe479(i8)

declare i32 @buk_8fead3aa5453b988c7ab0b8d6322c338(i64, i64)

declare i64 @buk_b202d141626112089a6545ade1103bfe(i64)

declare double @buk_4f91a6f0fd05fa067cb5f02d582f0dba(i16)

declare i64 @buk_c46590652761fb3e95ad5f5b110019da(i64)

declare i16 @buk_07b5592bf6d58e680820cdfedc857ba8(i16)

declare double @buk_19cd639af09b18ccfbb9af405add57a7(i32)

declare i32 @buk_c9879e0bd062ad4402d5fa2dd2c5e099(i32)

declare i32 @buk_4a46a3a9154ae0bb18b7be328d52c0a2(i64, i64)

declare i32 @buk_4afe04e6652be5f4b011e25ab22e2323(i32)

declare i64 @buk_3a4afd33c4e4cc685f23c8fecaf45879(i16)

declare i64 @buk_e863e8b8806fa764a945af4a3f30a3db(i16)

declare i64 @buk_c539b09bdb78ccd3a856b2be546076d3(i8)

declare i1 @buk_f070316a8a2a0c464efddb8d5df38886(i16, i16)

declare i32 @buk_b3f5fb3947660678e2f93d981a04b951(i1, i1)

declare i32 @buk_19621c0743e7cb264b5ff82346408777(i8)

declare i1 @buk_2ed7387516f514aa86bb349b16073e3c(i32, i32)

declare i32 @buk_65f66a04d2964c50e4f7d06e09ec0d61(i8, i8)

declare i1 @buk_1828bf5a7ffc4e7a2abb6835947fb811(i1, i1)

declare i64 @buk_f9b2f74390dd331a3ff74985861e62e4(i8)

declare i1 @buk_9536261dfddc3a71fa7519280e254792(i8, i8)

declare i64 @buk_add7a4689a99946df62e6b9bc278f111(i64)

declare i64 @buk_69b7857251aa20fd445c126f81b07e14(i64)

declare i32 @buk_b8727d22e62e35a71e0fc6763bb5790e(i8, i8)

declare double @buk_269e662e0152d28fc4d6351a6b3966fc(i32)

declare double @buk_cd9e6cf3c32735e97c79759414d8ca43(double)

declare i8 @buk_e9aa55b06f9ebdbb074d062b80e9b47f(i8)

declare i64 @buk_38e1fed15613891f1ef3d2565a5ec808(i8)

declare i64 @buk_37706812ee9d7c5ccde569e8c682fd4a(i64)

declare i32 @buk_f9d67658b7367875c6ad23baef9c53ad(i16)

declare i1 @buk_008d6c190f4472d08f0e57643889d92f(i64, i64)

declare i1 @buk_642c65207d619efb5dc2ed2beb82b7e6(i8, i8)

declare i64 @buk_0d759baa9af32f7edaca0b0229b31f38(i16)

declare i64 @buk_42cac01b1b51d934cc6c3806ccf8d9e3(i8)

declare double @buk_d2745bad0cbc8e9508c8146a832f3991(i8)

declare i1 @buk_73f089c25b6702d7865fc06f92d71071(i32, i32)

declare i1 @buk_b027cd3968783db75c0cb8e7f2de669f(i64, i64)

declare i8 @buk_b7cef9b7a21d00142419392ada321412(i8)

declare i64 @buk_6cdf484dadb58e097c328ba3201f808f(i64)

declare i32 @buk_d274c758185ebd677a83e2f556152817(i8)

declare i32 @buk_999f5adbef10457a8399c06018d5c5ae(i32)

declare i32 @buk_85573f869780a3725bbc25f4daea3f2c(i32, i32)

declare i32 @buk_32f3ae6159387bbbce1d7a5e48037599(i16)

declare i64 @buk_09a18a5595a320065e35d3cc508b4604(i32)

declare i64 @buk_e549320291496d9f288da345d4264292(i8)

declare i32 @buk_257e5afc16d43b77931c3149bcf2d223(i16)

declare float @buk_a3b535e18b735db62e1abc418337e282(i16)

declare i1 @buk_6ba50b95cb8121e301dc0a7ab66dcd98(i32, i32)

declare float @buk_23968873becb2fdbb128ea218cc97913(float)

declare i16 @buk_1021e596c703ad080cd334e56cf90dae(i16)

declare i64 @buk_803896ee3f19834c85fc6071a3abefe5(i64)

declare i16 @buk_53d24b2ec487a41aa6cd411826383899(i8)

declare i32 @buk_4f817c961f0b61990422dd4af9cbea33(i8)

declare double @buk_8b58a89cc64cf94020dfe766da585029(i8)

declare i32 @buk_40e09180f601b388d8c5da5eba864f26(i64, i64)

declare double @buk_7fee80e4380ee577894b77f2721277c5(double)

declare i32 @buk_6a4a80eef3b3a3419e7eb1875e249132(i16, i16)

declare i32 @buk_f3eb4d7cda056fd0eed5d92d62766123(i32)

declare i1 @buk_3c8df98cab4a1cef31dae5146fa86733(i32, i32)

declare i1 @buk_bcef776751f0a75d9a71c0a2c3d2d8b8(i32, i32)

declare %buk_type_64 @buk_f5540693a6ad45026915ce5a20ba3157(i32, %buk_type_64)

declare %buk_type_64 @buk_b63ad3b5da47247022a9d31664144ca5(i32, %buk_type_64)

declare %buk_type_64 @buk_c9220c3a51383ffebe87dffd1c38162f(i32, %buk_type_64)

declare %buk_type_64 @buk_6e2ce70abd0d69ef15acfcbaa796142f(i32, %buk_type_64)

declare i1 @buk_b8d284a1b1124140fa9e2937d6cf2435(i32, i32)

declare i1 @buk_f5025e9dc54255b96036bdc6e3ed1953(i32, i32)

define private %buk_callable_exit_147 @__buk_helper_44022c70351559f353938fcf0f02fc0725412d1ff8cf43029932c5dd90065d54(ptr %0, ptr %1) {
entry:
  %callable_target = call %buk_exit_279 @__buk_9f86d081_4bb8f0313329dde2369a07aeda9909d7a5d1e97d1b0f7ffdf450e8c628a9d3f3(ptr %1)
  %callable_target_tag = extractvalue %buk_exit_279 %callable_target, 0
  %callable_target_tag8 = zext i1 %callable_target_tag to i8
  %callable_target_success = extractvalue %buk_exit_279 %callable_target, 1
  %callable_outcome_tag = insertvalue %buk_callable_exit_147 undef, i8 %callable_target_tag8, 0
  %callable_outcome_success = insertvalue %buk_callable_exit_147 %callable_outcome_tag, %buk_unit %callable_target_success, 1
  ret %buk_callable_exit_147 %callable_outcome_success
}

define i32 @mainCRTStartup() {
entry:
  %system_allocator_context = alloca %buk_system_allocator_context, align 8
  %process_heap = call ptr @GetProcessHeap()
  %process_heap_available = icmp ne ptr %process_heap, null
  br i1 %process_heap_available, label %process_heap_ready, label %process_heap_unavailable

process_heap_ready:                               ; preds = %entry
  %system_heap_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_allocator_context, i32 0, i32 0
  store ptr %process_heap, ptr %system_heap_address, align 8
  %system_outstanding_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_allocator_context, i32 0, i32 1
  store i64 0, ptr %system_outstanding_address, align 8
  %argument_count_out = alloca i32, align 4
  %command_line = call ptr @GetCommandLineW()
  %argument_values = call ptr @CommandLineToArgvW(ptr %command_line, ptr %argument_count_out)
  %arguments_available = icmp ne ptr %argument_values, null
  br i1 %arguments_available, label %arguments_acquired, label %arguments_unavailable

process_heap_unavailable:                         ; preds = %entry
  call void @buk.trap()
  unreachable

arguments_acquired:                               ; preds = %process_heap_ready
  %argument_count = load i32, ptr %argument_count_out, align 4
  %argument_count_nonnegative = icmp sge i32 %argument_count, 0
  %arguments_empty = icmp eq i32 %argument_count, 0
  %argument_vector_available = icmp ne ptr %argument_values, null
  %argument_vector_valid = or i1 %arguments_empty, %argument_vector_available
  %arguments_input_valid = and i1 %argument_count_nonnegative, %argument_vector_valid
  br i1 %arguments_input_valid, label %arguments_valid, label %arguments_invalid

arguments_unavailable:                            ; preds = %process_heap_ready
  call void @ExitProcess(i32 102)
  unreachable

arguments_valid:                                  ; preds = %arguments_acquired
  %argument_count_size = zext i32 %argument_count to i64
  store i64 %argument_count_size, ptr @__buk_process_argument_count, align 8
  store ptr %argument_values, ptr @__buk_process_argument_values, align 8
  %system_allocator_context_word = ptrtoint ptr %system_allocator_context to i64
  %system_allocator = insertvalue %buk_captured_allocator { i64 ptrtoint (ptr @buk_system_allocator_provider to i64), i64 undef }, i64 %system_allocator_context_word, 1
  %main = call %buk_exit_280 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d(%buk_captured_allocator %system_allocator)
  %process_status = alloca i32, align 4
  %main_tag = extractvalue %buk_exit_280 %main, 0
  %main_succeeded = icmp eq i1 %main_tag, false
  br i1 %main_succeeded, label %success, label %escaped

arguments_invalid:                                ; preds = %arguments_acquired
  %0 = call ptr @LocalFree(ptr %argument_values)
  call void @ExitProcess(i32 102)
  unreachable

teardown:                                         ; preds = %escaped, %success
  %1 = call ptr @LocalFree(ptr %argument_values)
  %system_outstanding = load i64, ptr %system_outstanding_address, align 8
  %storage_is_balanced = icmp eq i64 %system_outstanding, 0
  br i1 %storage_is_balanced, label %storage_balanced, label %storage_leaked

success:                                          ; preds = %arguments_valid
  %main_success = extractvalue %buk_exit_280 %main, 1
  store i32 %main_success, ptr %process_status, align 4
  br label %teardown

escaped:                                          ; preds = %arguments_valid
  store i32 101, ptr %process_status, align 4
  br label %teardown

storage_balanced:                                 ; preds = %teardown
  call void @buk_oracle_sweep_v1()
  %process_status_value = load i32, ptr %process_status, align 4
  call void @ExitProcess(i32 %process_status_value)
  unreachable

storage_leaked:                                   ; preds = %teardown
  call void @buk.trap()
  unreachable
}

attributes #0 = { nocallback nofree nosync nounwind speculatable willreturn memory(none) }
