; ModuleID = 'Main'
source_filename = "Main"
target datalayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
target triple = "x86_64-pc-windows-msvc"

%buk_system_allocator_context = type { ptr, i64 }
%buk_async_frame_header = type { i8, i32, ptr, ptr, ptr, i32, i32, i32, ptr, ptr, ptr, i32, i8, i8 }
%buk_async_scheduler = type { ptr, i64, i64, ptr, i64, i64, i64, i64, i8, i8, i8, i64 }
%buk_shared_control_137 = type { i64, i64, i64, i64, %buk_type_137 }
%buk_type_137 = type { %buk_type_139 }
%buk_type_139 = type { [1 x i8] }
%buk_type_147 = type { ptr, i64 }
%buk_exit_282 = type { i8, i32, i32 }
%buk_captured_allocator = type { i64, i64 }
%buk_exit_283 = type { i1, i32 }
%buk_unit = type {}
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

define private i32 @__buk_9f86d081_62589d6081aa142e02479980098820c2509ef68aa8aea16af211194d2b8e6df0(ptr %0) {
bb0:
  %local_1 = alloca ptr, align 8
  store ptr %0, ptr %local_1, align 8
  %local_2 = alloca ptr, align 8
  %local_4 = alloca ptr, align 8
  %local_3 = alloca i32, align 4
  %load_1 = load ptr, ptr %local_1, align 8
  %shared_payload = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 4
  store ptr %shared_payload, ptr %local_2, align 8
  %load_2 = load ptr, ptr %local_2, align 8
  %view_field_address = getelementptr inbounds nuw %buk_type_137, ptr %load_2, i32 0, i32 0
  %array_storage = getelementptr inbounds nuw %buk_type_139, ptr %view_field_address, i32 0, i32 0
  %array_address = getelementptr [1 x i8], ptr %array_storage, i64 0, i64 0
  %array_span_address = insertvalue %buk_type_147 undef, ptr %array_address, 0
  %array_span_count = insertvalue %buk_type_147 %array_span_address, i64 1, 1
  %span_address = extractvalue %buk_type_147 %array_span_count, 0
  store ptr %span_address, ptr %local_4, align 8
  %load_4 = load ptr, ptr %local_4, align 8
  %call = call i32 @oracle_lexical_capture(ptr %load_4)
  store i32 %call, ptr %local_3, align 4
  %load_3 = load i32, ptr %local_3, align 4
  ret i32 %load_3
}

define private %buk_exit_282 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204() {
bb0:
  %scratch_panic_flag = alloca i1, align 1
  store i1 false, ptr %scratch_panic_flag, align 1
  %scratch_2_context = alloca { ptr, i64, i64 }, align 8
  %scratch_inactive = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  store ptr null, ptr %scratch_inactive, align 8
  %scratch_4_context = alloca { ptr, i64, i64 }, align 8
  %scratch_inactive1 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  store ptr null, ptr %scratch_inactive1, align 8
  %local_1 = alloca i32, align 4
  %local_2 = alloca %buk_captured_allocator, align 8
  %local_3 = alloca i32, align 4
  %local_9 = alloca i32, align 4
  %local_4 = alloca %buk_captured_allocator, align 8
  %local_10 = alloca %buk_type_137, align 8
  %local_13 = alloca i32, align 4
  %local_5 = alloca ptr, align 8
  %local_11 = alloca i32, align 4
  %local_6 = alloca i32, align 4
  %local_12 = alloca i32, align 4
  %local_7 = alloca i32, align 4
  %local_8 = alloca i32, align 4
  %invoke_success_2 = alloca ptr, align 8
  %invoke_failure_2 = alloca i32, align 4
  %checked_success_9 = alloca i32, align 4
  store i32 0, ptr %local_1, align 4
  %scratch_physical_reservation = call ptr @buk_oracle_region_enter_v1(i64 64)
  %scratch_base_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  store ptr %scratch_physical_reservation, ptr %scratch_base_address, align 8
  %scratch_capacity_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 1
  store i64 64, ptr %scratch_capacity_address, align 8
  %scratch_cursor_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 2
  store i64 0, ptr %scratch_cursor_address, align 8
  %scratch_context_word = ptrtoint ptr %scratch_2_context to i64
  %scratch_allocator_context = insertvalue %buk_captured_allocator { i64 ptrtoint (ptr @buk_scratch_allocator_provider to i64), i64 undef }, i64 %scratch_context_word, 1
  store %buk_captured_allocator %scratch_allocator_context, ptr %local_2, align 8
  store i32 0, ptr %local_3, align 4
  br label %bb1

bb1:                                              ; preds = %bb10, %bb0
  %load_3 = load i32, ptr %local_3, align 4
  store i32 %load_3, ptr %local_9, align 4
  %load_9 = load i32, ptr %local_9, align 4
  %lt = icmp slt i32 %load_9, 1
  br i1 %lt, label %bb2, label %bb4

bb2:                                              ; preds = %bb1
  %scratch_physical_reservation2 = call ptr @buk_oracle_region_enter_v1(i64 64)
  %scratch_base_address3 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  store ptr %scratch_physical_reservation2, ptr %scratch_base_address3, align 8
  %scratch_capacity_address4 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 1
  store i64 64, ptr %scratch_capacity_address4, align 8
  %scratch_cursor_address5 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 2
  store i64 0, ptr %scratch_cursor_address5, align 8
  %scratch_context_word6 = ptrtoint ptr %scratch_4_context to i64
  %scratch_allocator_context7 = insertvalue %buk_captured_allocator { i64 ptrtoint (ptr @buk_scratch_allocator_provider to i64), i64 undef }, i64 %scratch_context_word6, 1
  store %buk_captured_allocator %scratch_allocator_context7, ptr %local_4, align 8
  store %buk_type_137 { %buk_type_139 { [1 x i8] c"*" } }, ptr %local_10, align 1
  %load_10 = load %buk_type_137, ptr %local_10, align 1
  %load_4 = load %buk_captured_allocator, ptr %local_4, align 8
  %allocate_provider = extractvalue %buk_captured_allocator %load_4, 0
  %allocate_context = extractvalue %buk_captured_allocator %load_4, 1
  br i1 false, label %box_allocation_failed, label %box_allocate

bb3:                                              ; preds = %bb4
  %load_1 = load i32, ptr %local_1, align 4
  store i32 %load_1, ptr %local_13, align 4
  %load_13 = load i32, ptr %local_13, align 4
  %ne = icmp ne i32 %load_13, 42
  br i1 %ne, label %bb12, label %bb13

bb4:                                              ; preds = %bb1
  br label %bb3

bb5:                                              ; preds = %box_allocated
  %invoke_success = load ptr, ptr %invoke_success_2, align 8
  store ptr %invoke_success, ptr %local_5, align 8
  %load_5 = load ptr, ptr %local_5, align 8
  %call = call i32 @__buk_9f86d081_62589d6081aa142e02479980098820c2509ef68aa8aea16af211194d2b8e6df0(ptr %load_5)
  store i32 %call, ptr %local_1, align 4
  %load_58 = load ptr, ptr %local_5, align 8
  %shared_release_strong_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_58, i32 0, i32 0
  %0 = atomicrmw sub ptr %shared_release_strong_address, i64 1 seq_cst, align 8
  %shared_release_last = icmp eq i64 %0, 1
  br i1 %shared_release_last, label %shared_release_payload, label %shared_release_complete

bb6:                                              ; preds = %box_allocation_failed
  %scratch_panicked = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked, label %scratch_capacity_panic, label %typed_failure

bb7:                                              ; preds = %shared_release_complete
  store i32 0, ptr %local_6, align 4
  %load_6 = load i32, ptr %local_6, align 4
  %scratch_end_address17 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  %scratch_ended_reservation18 = load ptr, ptr %scratch_end_address17, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation18)
  store ptr null, ptr %scratch_end_address17, align 8
  %scratch_end_address19 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  %scratch_ended_reservation20 = load ptr, ptr %scratch_end_address19, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation20)
  store ptr null, ptr %scratch_end_address19, align 8
  %success = insertvalue %buk_exit_282 { i8 0, i32 undef, i32 undef }, i32 %load_6, 1
  ret %buk_exit_282 %success

bb8:                                              ; preds = %shared_release_complete
  br label %bb9

bb9:                                              ; preds = %bb8
  %call21 = call i32 @oracle_lexical_live()
  store i32 %call21, ptr %local_1, align 4
  %load_322 = load i32, ptr %local_3, align 4
  store i32 %load_322, ptr %local_12, align 4
  %load_12 = load i32, ptr %local_12, align 4
  %checked_add = call { i32, i1 } @llvm.sadd.with.overflow.i32(i32 %load_12, i32 1)
  %checked_add_value = extractvalue { i32, i1 } %checked_add, 0
  store i32 %checked_add_value, ptr %checked_success_9, align 4
  %checked_add_overflow = extractvalue { i32, i1 } %checked_add, 1
  br i1 %checked_add_overflow, label %bb11, label %bb10

bb10:                                             ; preds = %bb9
  %invoke_success23 = load i32, ptr %checked_success_9, align 4
  store i32 %invoke_success23, ptr %local_3, align 4
  %scratch_end_address24 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  %scratch_ended_reservation25 = load ptr, ptr %scratch_end_address24, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation25)
  store ptr null, ptr %scratch_end_address24, align 8
  br label %bb1

bb11:                                             ; preds = %bb9
  %scratch_end_address26 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  %scratch_ended_reservation27 = load ptr, ptr %scratch_end_address26, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation27)
  store ptr null, ptr %scratch_end_address26, align 8
  %scratch_end_address28 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  %scratch_ended_reservation29 = load ptr, ptr %scratch_end_address28, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation29)
  store ptr null, ptr %scratch_end_address28, align 8
  ret %buk_exit_282 { i8 2, i32 undef, i32 undef }

bb12:                                             ; preds = %bb3
  store i32 0, ptr %local_7, align 4
  %load_7 = load i32, ptr %local_7, align 4
  %scratch_end_address30 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  %scratch_ended_reservation31 = load ptr, ptr %scratch_end_address30, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation31)
  store ptr null, ptr %scratch_end_address30, align 8
  %scratch_end_address32 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  %scratch_ended_reservation33 = load ptr, ptr %scratch_end_address32, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation33)
  store ptr null, ptr %scratch_end_address32, align 8
  %success34 = insertvalue %buk_exit_282 { i8 0, i32 undef, i32 undef }, i32 %load_7, 1
  ret %buk_exit_282 %success34

bb13:                                             ; preds = %bb3
  br label %bb14

bb14:                                             ; preds = %bb13
  %call35 = call i32 @oracle_lexical_after()
  store i32 %call35, ptr %local_8, align 4
  %load_8 = load i32, ptr %local_8, align 4
  %scratch_end_address36 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  %scratch_ended_reservation37 = load ptr, ptr %scratch_end_address36, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation37)
  store ptr null, ptr %scratch_end_address36, align 8
  %scratch_end_address38 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  %scratch_ended_reservation39 = load ptr, ptr %scratch_end_address38, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation39)
  store ptr null, ptr %scratch_end_address38, align 8
  %success40 = insertvalue %buk_exit_282 { i8 0, i32 undef, i32 undef }, i32 %load_8, 1
  ret %buk_exit_282 %success40

box_allocate:                                     ; preds = %bb2
  %allocate_allocator_provider_present = icmp ne i64 %allocate_provider, 0
  %allocate_allocator_context_valid = icmp ne i64 %allocate_context, 0
  %allocate_allocator_valid = and i1 %allocate_allocator_provider_present, %allocate_allocator_context_valid
  br i1 %allocate_allocator_valid, label %allocate_allocator_authenticated, label %allocate_allocator_rejected

box_allocated:                                    ; preds = %allocate_allocator_operation_present
  %shared_strong_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %allocate_backing, i32 0, i32 0
  store i64 1, ptr %shared_strong_address, align 8
  %shared_weak_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %allocate_backing, i32 0, i32 1
  store i64 1, ptr %shared_weak_address, align 8
  %shared_provider_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %allocate_backing, i32 0, i32 2
  store i64 %allocate_provider, ptr %shared_provider_address, align 8
  %shared_context_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %allocate_backing, i32 0, i32 3
  store i64 %allocate_context, ptr %shared_context_address, align 8
  %shared_payload_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %allocate_backing, i32 0, i32 4
  store %buk_type_137 %load_10, ptr %shared_payload_address, align 1
  store ptr %allocate_backing, ptr %invoke_success_2, align 8
  br label %bb5

box_allocation_failed:                            ; preds = %allocate_allocator_operation_present, %bb2
  store i32 1, ptr %invoke_failure_2, align 4
  br label %bb6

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
  %allocate_backing = call ptr %allocate_allocator_operation(i64 %allocate_context, i64 40, i64 8)
  %allocate_uses_scratch = icmp eq i64 %allocate_provider, ptrtoint (ptr @buk_scratch_allocator_provider to i64)
  %allocate_exhausted = icmp eq ptr %allocate_backing, null
  %scratch_capacity_exhausted = and i1 %allocate_uses_scratch, %allocate_exhausted
  store i1 %scratch_capacity_exhausted, ptr %scratch_panic_flag, align 1
  %box_allocation_succeeded = icmp ne ptr %allocate_backing, null
  br i1 %box_allocation_succeeded, label %box_allocated, label %box_allocation_failed

allocate_allocator_operation_missing:             ; preds = %allocate_allocator_abi_valid
  call void @buk.trap()
  unreachable

shared_release_payload:                           ; preds = %bb5
  %shared_release_payload_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_58, i32 0, i32 4
  %shared_release_payload_value = load %buk_type_137, ptr %shared_release_payload_address, align 1
  %shared_release_implicit_weak_weak_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_58, i32 0, i32 1
  %1 = atomicrmw sub ptr %shared_release_implicit_weak_weak_address, i64 1 seq_cst, align 8
  %shared_release_implicit_weak_last = icmp eq i64 %1, 1
  br i1 %shared_release_implicit_weak_last, label %shared_release_implicit_weak_free, label %shared_release_implicit_weak_complete

shared_release_complete:                          ; preds = %shared_release_implicit_weak_complete, %bb5
  %load_19 = load i32, ptr %local_1, align 4
  store i32 %load_19, ptr %local_11, align 4
  %load_11 = load i32, ptr %local_11, align 4
  %ne10 = icmp ne i32 %load_11, 42
  br i1 %ne10, label %bb7, label %bb8

shared_release_implicit_weak_free:                ; preds = %shared_release_payload
  %shared_release_implicit_weak_provider_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_58, i32 0, i32 2
  %shared_release_implicit_weak_provider = load i64, ptr %shared_release_implicit_weak_provider_address, align 8
  %shared_release_implicit_weak_context_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_58, i32 0, i32 3
  %shared_release_implicit_weak_context = load i64, ptr %shared_release_implicit_weak_context_address, align 8
  %shared_release_implicit_weak_allocator_provider_present = icmp ne i64 %shared_release_implicit_weak_provider, 0
  %shared_release_implicit_weak_allocator_context_valid = icmp ne i64 %shared_release_implicit_weak_context, 0
  %shared_release_implicit_weak_allocator_valid = and i1 %shared_release_implicit_weak_allocator_provider_present, %shared_release_implicit_weak_allocator_context_valid
  br i1 %shared_release_implicit_weak_allocator_valid, label %shared_release_implicit_weak_allocator_authenticated, label %shared_release_implicit_weak_allocator_rejected

shared_release_implicit_weak_complete:            ; preds = %shared_release_implicit_weak_reclaim_complete, %shared_release_payload
  br label %shared_release_complete

shared_release_implicit_weak_allocator_authenticated: ; preds = %shared_release_implicit_weak_free
  %shared_release_implicit_weak_allocator_provider = inttoptr i64 %shared_release_implicit_weak_provider to ptr
  %shared_release_implicit_weak_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %shared_release_implicit_weak_allocator_provider, i32 0, i32 0
  %shared_release_implicit_weak_allocator_abi = load i64, ptr %shared_release_implicit_weak_allocator_abi_address, align 8
  %shared_release_implicit_weak_allocator_abi_matches = icmp eq i64 %shared_release_implicit_weak_allocator_abi, 1
  br i1 %shared_release_implicit_weak_allocator_abi_matches, label %shared_release_implicit_weak_allocator_abi_valid, label %shared_release_implicit_weak_allocator_abi_invalid

shared_release_implicit_weak_allocator_rejected:  ; preds = %shared_release_implicit_weak_free
  call void @buk.trap()
  unreachable

shared_release_implicit_weak_allocator_abi_valid: ; preds = %shared_release_implicit_weak_allocator_authenticated
  %shared_release_implicit_weak_allocator_operation_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %shared_release_implicit_weak_allocator_provider, i32 0, i32 3
  %shared_release_implicit_weak_allocator_operation = load ptr, ptr %shared_release_implicit_weak_allocator_operation_address, align 8
  %shared_release_implicit_weak_allocator_operation_valid = icmp ne ptr %shared_release_implicit_weak_allocator_operation, null
  br i1 %shared_release_implicit_weak_allocator_operation_valid, label %shared_release_implicit_weak_allocator_operation_present, label %shared_release_implicit_weak_allocator_operation_missing

shared_release_implicit_weak_allocator_abi_invalid: ; preds = %shared_release_implicit_weak_allocator_authenticated
  call void @buk.trap()
  unreachable

shared_release_implicit_weak_allocator_operation_present: ; preds = %shared_release_implicit_weak_allocator_abi_valid
  %shared_release_implicit_weak_reclaimed = call i1 %shared_release_implicit_weak_allocator_operation(i64 %shared_release_implicit_weak_context, ptr %load_58)
  br i1 %shared_release_implicit_weak_reclaimed, label %shared_release_implicit_weak_reclaim_complete, label %shared_release_implicit_weak_reclaim_failed

shared_release_implicit_weak_allocator_operation_missing: ; preds = %shared_release_implicit_weak_allocator_abi_valid
  call void @buk.trap()
  unreachable

shared_release_implicit_weak_reclaim_complete:    ; preds = %shared_release_implicit_weak_allocator_operation_present
  br label %shared_release_implicit_weak_complete

shared_release_implicit_weak_reclaim_failed:      ; preds = %shared_release_implicit_weak_allocator_operation_present
  call void @buk.trap()
  unreachable

typed_failure:                                    ; preds = %bb6
  %invoke_failure = load i32, ptr %invoke_failure_2, align 4
  %scratch_end_address13 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  %scratch_ended_reservation14 = load ptr, ptr %scratch_end_address13, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation14)
  store ptr null, ptr %scratch_end_address13, align 8
  %scratch_end_address15 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  %scratch_ended_reservation16 = load ptr, ptr %scratch_end_address15, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation16)
  store ptr null, ptr %scratch_end_address15, align 8
  %failure = insertvalue %buk_exit_282 { i8 1, i32 undef, i32 undef }, i32 %invoke_failure, 2
  ret %buk_exit_282 %failure

scratch_capacity_panic:                           ; preds = %bb6
  %scratch_end_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_2_context, i32 0, i32 0
  %scratch_ended_reservation = load ptr, ptr %scratch_end_address, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation)
  store ptr null, ptr %scratch_end_address, align 8
  %scratch_end_address11 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_4_context, i32 0, i32 0
  %scratch_ended_reservation12 = load ptr, ptr %scratch_end_address11, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation12)
  store ptr null, ptr %scratch_end_address11, align 8
  ret %buk_exit_282 { i8 2, i32 undef, i32 undef }
}

define private %buk_exit_283 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d() {
bb0:
  %local_4 = alloca i32, align 4
  %local_1 = alloca i32, align 4
  %local_2 = alloca i32, align 4
  %local_3 = alloca i32, align 4
  %local_5 = alloca i32, align 4
  %invoke_success_0 = alloca i32, align 4
  %invoke_failure_0 = alloca i32, align 4
  %invoke_failure_panic = call %buk_exit_282 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204()
  %invoke_tag = extractvalue %buk_exit_282 %invoke_failure_panic, 0
  %invoke_success = extractvalue %buk_exit_282 %invoke_failure_panic, 1
  store i32 %invoke_success, ptr %invoke_success_0, align 4
  %invoke_failure = extractvalue %buk_exit_282 %invoke_failure_panic, 2
  store i32 %invoke_failure, ptr %invoke_failure_0, align 4
  %invoke_succeeded = icmp eq i8 %invoke_tag, 0
  br i1 %invoke_succeeded, label %bb3, label %panic_dispatch_0

bb1:                                              ; preds = %bb4
  %load_1 = load i32, ptr %local_1, align 4
  store i32 %load_1, ptr %local_2, align 4
  br label %bb9

bb2:                                              ; preds = %bb6, %bb3
  %load_4 = load i32, ptr %local_4, align 4
  store i32 %load_4, ptr %local_5, align 4
  %load_5 = load i32, ptr %local_5, align 4
  %success = insertvalue %buk_exit_283 { i1 false, i32 undef }, i32 %load_5, 1
  ret %buk_exit_283 %success

bb3:                                              ; preds = %bb0
  %invoke_success1 = load i32, ptr %invoke_success_0, align 4
  store i32 %invoke_success1, ptr %local_4, align 4
  br label %bb2

bb4:                                              ; preds = %panic_dispatch_0
  %invoke_failure2 = load i32, ptr %invoke_failure_0, align 4
  store i32 %invoke_failure2, ptr %local_1, align 4
  br label %bb1

bb5:                                              ; preds = %panic_dispatch_0
  ret %buk_exit_283 { i1 true, i32 undef }

bb6:                                              ; preds = %bb7
  %load_3 = load i32, ptr %local_3, align 4
  store i32 %load_3, ptr %local_4, align 4
  br label %bb2

bb7:                                              ; preds = %bb9
  store i32 0, ptr %local_3, align 4
  br label %bb6

bb9:                                              ; preds = %bb1
  br label %bb7

panic_dispatch_0:                                 ; preds = %bb0
  %invoke_failed = icmp eq i8 %invoke_tag, 1
  br i1 %invoke_failed, label %bb4, label %bb5
}

define private %buk_unit @__buk_9f86d081_69bcdd6e7eb7efa745f3bde5be5ffea85737f884a172e837ef65abc80f2747ee(ptr %0) {
bb0:
  %local_1 = alloca ptr, align 8
  store ptr %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load ptr, ptr %local_1, align 8
  %shared_release_strong_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 0
  %1 = atomicrmw sub ptr %shared_release_strong_address, i64 1 seq_cst, align 8
  %shared_release_last = icmp eq i64 %1, 1
  br i1 %shared_release_last, label %shared_release_payload, label %shared_release_complete

shared_release_payload:                           ; preds = %bb0
  %shared_release_payload_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 4
  %shared_release_payload_value = load %buk_type_137, ptr %shared_release_payload_address, align 1
  %shared_release_implicit_weak_weak_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 1
  %2 = atomicrmw sub ptr %shared_release_implicit_weak_weak_address, i64 1 seq_cst, align 8
  %shared_release_implicit_weak_last = icmp eq i64 %2, 1
  br i1 %shared_release_implicit_weak_last, label %shared_release_implicit_weak_free, label %shared_release_implicit_weak_complete

shared_release_complete:                          ; preds = %shared_release_implicit_weak_complete, %bb0
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2

shared_release_implicit_weak_free:                ; preds = %shared_release_payload
  %shared_release_implicit_weak_provider_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 2
  %shared_release_implicit_weak_provider = load i64, ptr %shared_release_implicit_weak_provider_address, align 8
  %shared_release_implicit_weak_context_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 3
  %shared_release_implicit_weak_context = load i64, ptr %shared_release_implicit_weak_context_address, align 8
  %shared_release_implicit_weak_allocator_provider_present = icmp ne i64 %shared_release_implicit_weak_provider, 0
  %shared_release_implicit_weak_allocator_context_valid = icmp ne i64 %shared_release_implicit_weak_context, 0
  %shared_release_implicit_weak_allocator_valid = and i1 %shared_release_implicit_weak_allocator_provider_present, %shared_release_implicit_weak_allocator_context_valid
  br i1 %shared_release_implicit_weak_allocator_valid, label %shared_release_implicit_weak_allocator_authenticated, label %shared_release_implicit_weak_allocator_rejected

shared_release_implicit_weak_complete:            ; preds = %shared_release_implicit_weak_reclaim_complete, %shared_release_payload
  br label %shared_release_complete

shared_release_implicit_weak_allocator_authenticated: ; preds = %shared_release_implicit_weak_free
  %shared_release_implicit_weak_allocator_provider = inttoptr i64 %shared_release_implicit_weak_provider to ptr
  %shared_release_implicit_weak_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %shared_release_implicit_weak_allocator_provider, i32 0, i32 0
  %shared_release_implicit_weak_allocator_abi = load i64, ptr %shared_release_implicit_weak_allocator_abi_address, align 8
  %shared_release_implicit_weak_allocator_abi_matches = icmp eq i64 %shared_release_implicit_weak_allocator_abi, 1
  br i1 %shared_release_implicit_weak_allocator_abi_matches, label %shared_release_implicit_weak_allocator_abi_valid, label %shared_release_implicit_weak_allocator_abi_invalid

shared_release_implicit_weak_allocator_rejected:  ; preds = %shared_release_implicit_weak_free
  call void @buk.trap()
  unreachable

shared_release_implicit_weak_allocator_abi_valid: ; preds = %shared_release_implicit_weak_allocator_authenticated
  %shared_release_implicit_weak_allocator_operation_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %shared_release_implicit_weak_allocator_provider, i32 0, i32 3
  %shared_release_implicit_weak_allocator_operation = load ptr, ptr %shared_release_implicit_weak_allocator_operation_address, align 8
  %shared_release_implicit_weak_allocator_operation_valid = icmp ne ptr %shared_release_implicit_weak_allocator_operation, null
  br i1 %shared_release_implicit_weak_allocator_operation_valid, label %shared_release_implicit_weak_allocator_operation_present, label %shared_release_implicit_weak_allocator_operation_missing

shared_release_implicit_weak_allocator_abi_invalid: ; preds = %shared_release_implicit_weak_allocator_authenticated
  call void @buk.trap()
  unreachable

shared_release_implicit_weak_allocator_operation_present: ; preds = %shared_release_implicit_weak_allocator_abi_valid
  %shared_release_implicit_weak_reclaimed = call i1 %shared_release_implicit_weak_allocator_operation(i64 %shared_release_implicit_weak_context, ptr %load_1)
  br i1 %shared_release_implicit_weak_reclaimed, label %shared_release_implicit_weak_reclaim_complete, label %shared_release_implicit_weak_reclaim_failed

shared_release_implicit_weak_allocator_operation_missing: ; preds = %shared_release_implicit_weak_allocator_abi_valid
  call void @buk.trap()
  unreachable

shared_release_implicit_weak_reclaim_complete:    ; preds = %shared_release_implicit_weak_allocator_operation_present
  br label %shared_release_implicit_weak_complete

shared_release_implicit_weak_reclaim_failed:      ; preds = %shared_release_implicit_weak_allocator_operation_present
  call void @buk.trap()
  unreachable
}

define private %buk_unit @__buk_9f86d081_a2616cb1fb85a895b4654363bc44d9397f79b18716988bdf1e5deab3f78d4224(ptr %0) {
bb0:
  %local_1 = alloca ptr, align 8
  store ptr %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load ptr, ptr %local_1, align 8
  %weak_release_weak_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 1
  %1 = atomicrmw sub ptr %weak_release_weak_address, i64 1 seq_cst, align 8
  %weak_release_last = icmp eq i64 %1, 1
  br i1 %weak_release_last, label %weak_release_free, label %weak_release_complete

weak_release_free:                                ; preds = %bb0
  %weak_release_provider_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 2
  %weak_release_provider = load i64, ptr %weak_release_provider_address, align 8
  %weak_release_context_address = getelementptr inbounds nuw %buk_shared_control_137, ptr %load_1, i32 0, i32 3
  %weak_release_context = load i64, ptr %weak_release_context_address, align 8
  %weak_release_allocator_provider_present = icmp ne i64 %weak_release_provider, 0
  %weak_release_allocator_context_valid = icmp ne i64 %weak_release_context, 0
  %weak_release_allocator_valid = and i1 %weak_release_allocator_provider_present, %weak_release_allocator_context_valid
  br i1 %weak_release_allocator_valid, label %weak_release_allocator_authenticated, label %weak_release_allocator_rejected

weak_release_complete:                            ; preds = %weak_release_reclaim_complete, %bb0
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2

weak_release_allocator_authenticated:             ; preds = %weak_release_free
  %weak_release_allocator_provider = inttoptr i64 %weak_release_provider to ptr
  %weak_release_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %weak_release_allocator_provider, i32 0, i32 0
  %weak_release_allocator_abi = load i64, ptr %weak_release_allocator_abi_address, align 8
  %weak_release_allocator_abi_matches = icmp eq i64 %weak_release_allocator_abi, 1
  br i1 %weak_release_allocator_abi_matches, label %weak_release_allocator_abi_valid, label %weak_release_allocator_abi_invalid

weak_release_allocator_rejected:                  ; preds = %weak_release_free
  call void @buk.trap()
  unreachable

weak_release_allocator_abi_valid:                 ; preds = %weak_release_allocator_authenticated
  %weak_release_allocator_operation_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %weak_release_allocator_provider, i32 0, i32 3
  %weak_release_allocator_operation = load ptr, ptr %weak_release_allocator_operation_address, align 8
  %weak_release_allocator_operation_valid = icmp ne ptr %weak_release_allocator_operation, null
  br i1 %weak_release_allocator_operation_valid, label %weak_release_allocator_operation_present, label %weak_release_allocator_operation_missing

weak_release_allocator_abi_invalid:               ; preds = %weak_release_allocator_authenticated
  call void @buk.trap()
  unreachable

weak_release_allocator_operation_present:         ; preds = %weak_release_allocator_abi_valid
  %weak_release_reclaimed = call i1 %weak_release_allocator_operation(i64 %weak_release_context, ptr %load_1)
  br i1 %weak_release_reclaimed, label %weak_release_reclaim_complete, label %weak_release_reclaim_failed

weak_release_allocator_operation_missing:         ; preds = %weak_release_allocator_abi_valid
  call void @buk.trap()
  unreachable

weak_release_reclaim_complete:                    ; preds = %weak_release_allocator_operation_present
  br label %weak_release_complete

weak_release_reclaim_failed:                      ; preds = %weak_release_allocator_operation_present
  call void @buk.trap()
  unreachable
}

declare i1 @buk_338831888dbc3cb89de4b1d474a0f69a(i16, i16)

declare i32 @buk_612a908c221f263071aa639ea10555ac(i32, i32)

declare i32 @buk_39060484968abfcb76d094f37c0cf39d(i16, i16)

declare i1 @buk_4f7cdff22985f419a95eade338d7aaa7(i64, i64)

declare i32 @buk_a0e420a3f75176a581b27f18a3643fb0(i64, i64)

declare i32 @buk_088898b94c454fc08487ae9aeab15eab(i32, i32)

declare i1 @buk_5d329821bcce61f47f370e1b97a8023b(i64, i64)

declare i32 @buk_8fead3aa5453b988c7ab0b8d6322c338(i64, i64)

declare i32 @buk_4a46a3a9154ae0bb18b7be328d52c0a2(i64, i64)

declare i1 @buk_f070316a8a2a0c464efddb8d5df38886(i16, i16)

declare i32 @buk_b3f5fb3947660678e2f93d981a04b951(i1, i1)

declare i1 @buk_2ed7387516f514aa86bb349b16073e3c(i32, i32)

declare i32 @buk_65f66a04d2964c50e4f7d06e09ec0d61(i8, i8)

declare i1 @buk_1828bf5a7ffc4e7a2abb6835947fb811(i1, i1)

declare i1 @buk_9536261dfddc3a71fa7519280e254792(i8, i8)

declare i32 @buk_b8727d22e62e35a71e0fc6763bb5790e(i8, i8)

declare i1 @buk_008d6c190f4472d08f0e57643889d92f(i64, i64)

declare i1 @buk_642c65207d619efb5dc2ed2beb82b7e6(i8, i8)

declare i1 @buk_73f089c25b6702d7865fc06f92d71071(i32, i32)

declare i1 @buk_b027cd3968783db75c0cb8e7f2de669f(i64, i64)

declare i32 @buk_85573f869780a3725bbc25f4daea3f2c(i32, i32)

declare i1 @buk_6ba50b95cb8121e301dc0a7ab66dcd98(i32, i32)

declare i32 @buk_40e09180f601b388d8c5da5eba864f26(i64, i64)

declare i32 @buk_6a4a80eef3b3a3419e7eb1875e249132(i16, i16)

declare i1 @buk_3c8df98cab4a1cef31dae5146fa86733(i32, i32)

declare i1 @buk_bcef776751f0a75d9a71c0a2c3d2d8b8(i32, i32)

declare %buk_type_64 @buk_f5540693a6ad45026915ce5a20ba3157(i32, %buk_type_64)

declare %buk_type_64 @buk_b63ad3b5da47247022a9d31664144ca5(i32, %buk_type_64)

declare %buk_type_64 @buk_c9220c3a51383ffebe87dffd1c38162f(i32, %buk_type_64)

declare %buk_type_64 @buk_6e2ce70abd0d69ef15acfcbaa796142f(i32, %buk_type_64)

declare i1 @buk_b8d284a1b1124140fa9e2937d6cf2435(i32, i32)

declare i1 @buk_f5025e9dc54255b96036bdc6e3ed1953(i32, i32)

declare i32 @oracle_lexical_capture(ptr)

declare i32 @oracle_lexical_live()

declare i32 @oracle_lexical_after()

; Function Attrs: nocallback nofree nosync nounwind speculatable willreturn memory(none)
declare { i32, i1 } @llvm.sadd.with.overflow.i32(i32, i32) #0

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
  %main = call %buk_exit_283 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d()
  %process_status = alloca i32, align 4
  %main_tag = extractvalue %buk_exit_283 %main, 0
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
  %main_success = extractvalue %buk_exit_283 %main, 1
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
