; ModuleID = 'Main'
source_filename = "Main"
target datalayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
target triple = "x86_64-pc-windows-msvc"

%buk_system_allocator_context = type { ptr, i64 }
%buk_async_frame_header = type { i8, i32, ptr, ptr, ptr, i32, i32, i32, ptr, ptr, ptr, i32, i8, i8 }
%buk_async_scheduler = type { ptr, i64, i64, ptr, i64, i64, i64, i64, i8, i8, i8, i64 }
%buk_exit_289 = type { i8, %buk_type_214, i32 }
%buk_type_214 = type { ptr, i64, i64, i64, i64, i64, i64 }
%buk_captured_allocator = type { i64, i64 }
%buk_type_208 = type { i32 }
%buk_type_211 = type { i32, ptr }
%buk_shared_control_208 = type { i64, i64, i64, i64, %buk_type_208 }
%buk_exit_301 = type { i8, %buk_type_214, i32 }
%buk_unit = type {}
%buk_exit_290 = type { i1, i32 }
%buk_type_209 = type { ptr }
%buk_type_225 = type { ptr, i64 }
%buk_exit_294 = type { i1, %buk_type_215 }
%buk_type_215 = type { i32, %buk_type_209 }
%buk_type_64 = type { i32 }
%buk_exit_303 = type { i8, %buk_type_214, i32 }
%buk_exit_304 = type { i1, i1 }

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

define private %buk_exit_289 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204(i32 %0, %buk_captured_allocator %1) {
bb0:
  %scratch_panic_flag = alloca i1, align 1
  store i1 false, ptr %scratch_panic_flag, align 1
  %scratch_3_context = alloca { ptr, i64, i64 }, align 8
  %scratch_inactive = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  store ptr null, ptr %scratch_inactive, align 8
  %local_1 = alloca i32, align 4
  store i32 %0, ptr %local_1, align 4
  %local_2 = alloca %buk_captured_allocator, align 8
  store %buk_captured_allocator %1, ptr %local_2, align 8
  %local_3 = alloca %buk_captured_allocator, align 8
  %local_7 = alloca ptr, align 8
  %local_4 = alloca i32, align 4
  %local_12 = alloca %buk_type_208, align 8
  %local_5 = alloca i32, align 4
  %local_8 = alloca ptr, align 8
  %local_9 = alloca %buk_type_211, align 8
  %local_10 = alloca %buk_type_214, align 8
  %local_11 = alloca %buk_type_214, align 8
  %invoke_success_0 = alloca ptr, align 8
  %invoke_failure_0 = alloca i32, align 4
  %refcount_success_2 = alloca ptr, align 8
  %invoke_success_9 = alloca %buk_type_214, align 8
  %invoke_failure_9 = alloca i32, align 4
  %scratch_physical_reservation = call ptr @buk_oracle_region_enter_v1(i64 256)
  %scratch_base_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  store ptr %scratch_physical_reservation, ptr %scratch_base_address, align 8
  %scratch_capacity_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 1
  store i64 256, ptr %scratch_capacity_address, align 8
  %scratch_cursor_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 2
  store i64 0, ptr %scratch_cursor_address, align 8
  %scratch_context_word = ptrtoint ptr %scratch_3_context to i64
  %scratch_allocator_context = insertvalue %buk_captured_allocator { i64 ptrtoint (ptr @buk_scratch_allocator_provider to i64), i64 undef }, i64 %scratch_context_word, 1
  store %buk_captured_allocator %scratch_allocator_context, ptr %local_3, align 8
  store %buk_type_208 { i32 40 }, ptr %local_12, align 4
  %load_12 = load %buk_type_208, ptr %local_12, align 4
  %load_3 = load %buk_captured_allocator, ptr %local_3, align 8
  %allocate_provider = extractvalue %buk_captured_allocator %load_3, 0
  %allocate_context = extractvalue %buk_captured_allocator %load_3, 1
  br i1 false, label %box_allocation_failed, label %box_allocate

bb1:                                              ; preds = %bb4
  %load_4 = load i32, ptr %local_4, align 4
  store i32 %load_4, ptr %local_5, align 4
  br label %bb8

bb2:                                              ; preds = %bb3
  %load_7 = load ptr, ptr %local_7, align 8
  store ptr %load_7, ptr %local_8, align 8
  %load_8 = load ptr, ptr %local_8, align 8
  %shared_strong_address1 = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_8, i32 0, i32 0
  br label %shared_strong_increment

bb3:                                              ; preds = %box_allocated
  %invoke_success = load ptr, ptr %invoke_success_0, align 8
  store ptr %invoke_success, ptr %local_7, align 8
  br label %bb2

bb4:                                              ; preds = %box_allocation_failed
  %invoke_failure = load i32, ptr %invoke_failure_0, align 4
  store i32 %invoke_failure, ptr %local_4, align 4
  br label %bb1

bb6:                                              ; preds = %bb8
  %scratch_end_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  %scratch_ended_reservation = load ptr, ptr %scratch_end_address, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation)
  store ptr null, ptr %scratch_end_address, align 8
  ret %buk_exit_289 { i8 2, %buk_type_214 undef, i32 undef }

bb8:                                              ; preds = %bb1
  br label %bb6

bb9:                                              ; preds = %shared_strong_complete
  %invoke_success2 = load ptr, ptr %refcount_success_2, align 8
  %call = call %buk_type_211 @__buk_9f86d081_df4c7f2574cf5094004c668d8d02c3fa3d5a4e89b2cfba97bc645fd5ad2cc7e7(ptr %invoke_success2)
  store %buk_type_211 %call, ptr %local_9, align 8
  %load_2 = load %buk_captured_allocator, ptr %local_2, align 8
  %load_1 = load i32, ptr %local_1, align 4
  %invoke_failure_panic = call %buk_exit_301 @__buk_9f86d081_0b97e94893f613757fcbb28e47b52b3889b1ccfc3223d78855b7802238971857(ptr %local_9, i32 %load_1, %buk_captured_allocator %load_2)
  %invoke_tag = extractvalue %buk_exit_301 %invoke_failure_panic, 0
  %invoke_success3 = extractvalue %buk_exit_301 %invoke_failure_panic, 1
  store %buk_type_214 %invoke_success3, ptr %invoke_success_9, align 8
  %invoke_failure4 = extractvalue %buk_exit_301 %invoke_failure_panic, 2
  store i32 %invoke_failure4, ptr %invoke_failure_9, align 4
  %invoke_succeeded = icmp eq i8 %invoke_tag, 0
  br i1 %invoke_succeeded, label %bb11, label %panic_dispatch_9

bb10:                                             ; preds = %shared_strong_overflow
  %load_85 = load ptr, ptr %local_8, align 8
  %call6 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_85)
  %scratch_end_address7 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  %scratch_ended_reservation8 = load ptr, ptr %scratch_end_address7, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation8)
  store ptr null, ptr %scratch_end_address7, align 8
  ret %buk_exit_289 { i8 2, %buk_type_214 undef, i32 undef }

bb11:                                             ; preds = %bb9
  %invoke_success9 = load %buk_type_214, ptr %invoke_success_9, align 8
  store %buk_type_214 %invoke_success9, ptr %local_10, align 8
  %load_10 = load %buk_type_214, ptr %local_10, align 8
  store %buk_type_214 %load_10, ptr %local_11, align 8
  %load_9 = load %buk_type_211, ptr %local_9, align 8
  %call10 = call %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_211 %load_9)
  %load_811 = load ptr, ptr %local_8, align 8
  %call12 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_811)
  %load_11 = load %buk_type_214, ptr %local_11, align 8
  %scratch_end_address13 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  %scratch_ended_reservation14 = load ptr, ptr %scratch_end_address13, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation14)
  store ptr null, ptr %scratch_end_address13, align 8
  %success = insertvalue %buk_exit_289 { i8 0, %buk_type_214 undef, i32 undef }, %buk_type_214 %load_11, 1
  ret %buk_exit_289 %success

bb12:                                             ; preds = %panic_dispatch_9
  %load_915 = load %buk_type_211, ptr %local_9, align 8
  %call16 = call %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_211 %load_915)
  %load_817 = load ptr, ptr %local_8, align 8
  %call18 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_817)
  %scratch_panicked = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked, label %scratch_capacity_panic, label %typed_failure

bb13:                                             ; preds = %panic_dispatch_9
  %load_924 = load %buk_type_211, ptr %local_9, align 8
  %call25 = call %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_211 %load_924)
  %load_826 = load ptr, ptr %local_8, align 8
  %call27 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_826)
  %scratch_end_address28 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  %scratch_ended_reservation29 = load ptr, ptr %scratch_end_address28, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation29)
  store ptr null, ptr %scratch_end_address28, align 8
  ret %buk_exit_289 { i8 2, %buk_type_214 undef, i32 undef }

box_allocate:                                     ; preds = %bb0
  %allocate_allocator_provider_present = icmp ne i64 %allocate_provider, 0
  %allocate_allocator_context_valid = icmp ne i64 %allocate_context, 0
  %allocate_allocator_valid = and i1 %allocate_allocator_provider_present, %allocate_allocator_context_valid
  br i1 %allocate_allocator_valid, label %allocate_allocator_authenticated, label %allocate_allocator_rejected

box_allocated:                                    ; preds = %allocate_allocator_operation_present
  %shared_strong_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %allocate_backing, i32 0, i32 0
  store i64 1, ptr %shared_strong_address, align 8
  %shared_weak_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %allocate_backing, i32 0, i32 1
  store i64 1, ptr %shared_weak_address, align 8
  %shared_provider_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %allocate_backing, i32 0, i32 2
  store i64 %allocate_provider, ptr %shared_provider_address, align 8
  %shared_context_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %allocate_backing, i32 0, i32 3
  store i64 %allocate_context, ptr %shared_context_address, align 8
  %shared_payload_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %allocate_backing, i32 0, i32 4
  store %buk_type_208 %load_12, ptr %shared_payload_address, align 4
  store ptr %allocate_backing, ptr %invoke_success_0, align 8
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

shared_strong_increment:                          ; preds = %shared_strong_attempt, %bb2
  %2 = atomicrmw or ptr %shared_strong_address1, i64 0 seq_cst, align 8
  %shared_strong_at_limit = icmp eq i64 %2, -1
  br i1 %shared_strong_at_limit, label %shared_strong_overflow, label %shared_strong_attempt

shared_strong_attempt:                            ; preds = %shared_strong_increment
  %shared_strong_next = add i64 %2, 1
  %3 = cmpxchg ptr %shared_strong_address1, i64 %2, i64 %shared_strong_next seq_cst seq_cst, align 8
  %shared_strong_won = extractvalue { i64, i1 } %3, 1
  br i1 %shared_strong_won, label %shared_strong_complete, label %shared_strong_increment

shared_strong_overflow:                           ; preds = %shared_strong_increment
  br label %bb10

shared_strong_complete:                           ; preds = %shared_strong_attempt
  store ptr %load_8, ptr %refcount_success_2, align 8
  br label %bb9

panic_dispatch_9:                                 ; preds = %bb9
  %invoke_failed = icmp eq i8 %invoke_tag, 1
  br i1 %invoke_failed, label %bb12, label %bb13

typed_failure:                                    ; preds = %bb12
  %invoke_failure21 = load i32, ptr %invoke_failure_9, align 4
  %scratch_end_address22 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  %scratch_ended_reservation23 = load ptr, ptr %scratch_end_address22, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation23)
  store ptr null, ptr %scratch_end_address22, align 8
  %failure = insertvalue %buk_exit_289 { i8 1, %buk_type_214 undef, i32 undef }, i32 %invoke_failure21, 2
  ret %buk_exit_289 %failure

scratch_capacity_panic:                           ; preds = %bb12
  %scratch_end_address19 = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  %scratch_ended_reservation20 = load ptr, ptr %scratch_end_address19, align 8
  call void @buk_oracle_region_end_v1(ptr %scratch_ended_reservation20)
  store ptr null, ptr %scratch_end_address19, align 8
  ret %buk_exit_289 { i8 2, %buk_type_214 undef, i32 undef }
}

define private %buk_exit_290 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d(%buk_captured_allocator %0) {
bb0:
  %local_1 = alloca %buk_captured_allocator, align 8
  store %buk_captured_allocator %0, ptr %local_1, align 8
  %local_2 = alloca i32, align 4
  %local_6 = alloca %buk_type_214, align 8
  %local_3 = alloca i32, align 4
  %local_9 = alloca i32, align 4
  %local_4 = alloca i32, align 4
  %local_7 = alloca %buk_type_214, align 8
  %local_10 = alloca ptr, align 8
  %local_11 = alloca i32, align 4
  %local_8 = alloca i32, align 4
  %invoke_success_0 = alloca %buk_type_214, align 8
  %invoke_failure_0 = alloca i32, align 4
  %checked_success_2 = alloca i32, align 4
  store i32 0, ptr %local_2, align 4
  %load_2 = load i32, ptr %local_2, align 4
  store i32 %load_2, ptr %local_9, align 4
  %load_9 = load i32, ptr %local_9, align 4
  %load_1 = load %buk_captured_allocator, ptr %local_1, align 8
  %invoke_failure_panic = call %buk_exit_289 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204(i32 %load_9, %buk_captured_allocator %load_1)
  %invoke_tag = extractvalue %buk_exit_289 %invoke_failure_panic, 0
  %invoke_success = extractvalue %buk_exit_289 %invoke_failure_panic, 1
  store %buk_type_214 %invoke_success, ptr %invoke_success_0, align 8
  %invoke_failure = extractvalue %buk_exit_289 %invoke_failure_panic, 2
  store i32 %invoke_failure, ptr %invoke_failure_0, align 4
  %invoke_succeeded = icmp eq i8 %invoke_tag, 0
  br i1 %invoke_succeeded, label %bb3, label %panic_dispatch_0

bb1:                                              ; preds = %bb4
  %load_3 = load i32, ptr %local_3, align 4
  store i32 %load_3, ptr %local_4, align 4
  br label %bb9

bb2:                                              ; preds = %bb3
  %load_6 = load %buk_type_214, ptr %local_6, align 8
  store %buk_type_214 %load_6, ptr %local_7, align 8
  %load_7 = load %buk_type_214, ptr %local_7, align 8
  %list_address_backing = extractvalue %buk_type_214 %load_7, 0
  %list_address_cursor = extractvalue %buk_type_214 %load_7, 6
  %list_address_live = getelementptr %buk_type_209, ptr %list_address_backing, i64 %list_address_cursor
  %list_span_address = insertvalue %buk_type_225 undef, ptr %list_address_live, 0
  %list_count = extractvalue %buk_type_214 %load_7, 1
  %list_span_count = insertvalue %buk_type_225 %list_span_address, i64 %list_count, 1
  %span_address = extractvalue %buk_type_225 %list_span_count, 0
  store ptr %span_address, ptr %local_10, align 8
  %load_10 = load ptr, ptr %local_10, align 8
  %call = call i32 @oracle_observe(ptr %load_10)
  store i32 %call, ptr %local_11, align 4
  %load_11 = load i32, ptr %local_11, align 4
  %checked_add = call { i32, i1 } @llvm.sadd.with.overflow.i32(i32 %load_11, i32 2)
  %checked_add_value = extractvalue { i32, i1 } %checked_add, 0
  store i32 %checked_add_value, ptr %checked_success_2, align 4
  %checked_add_overflow = extractvalue { i32, i1 } %checked_add, 1
  br i1 %checked_add_overflow, label %bb11, label %bb10

bb3:                                              ; preds = %bb0
  %invoke_success1 = load %buk_type_214, ptr %invoke_success_0, align 8
  store %buk_type_214 %invoke_success1, ptr %local_6, align 8
  br label %bb2

bb4:                                              ; preds = %panic_dispatch_0
  %invoke_failure2 = load i32, ptr %invoke_failure_0, align 4
  store i32 %invoke_failure2, ptr %local_3, align 4
  br label %bb1

bb5:                                              ; preds = %panic_dispatch_0
  ret %buk_exit_290 { i1 true, i32 undef }

bb7:                                              ; preds = %bb9
  call void @buk.trap()
  unreachable

bb9:                                              ; preds = %bb1
  br label %bb7

bb10:                                             ; preds = %bb2
  %invoke_success3 = load i32, ptr %checked_success_2, align 4
  store i32 %invoke_success3, ptr %local_8, align 4
  %load_74 = load %buk_type_214, ptr %local_7, align 8
  %call5 = call %buk_unit @__buk_9f86d081_a984972e7b3b491d10ec62ad71c01f17aa3587e36a51fdbe0a0a027a482526b8(%buk_type_214 %load_74)
  %load_8 = load i32, ptr %local_8, align 4
  %success = insertvalue %buk_exit_290 { i1 false, i32 undef }, i32 %load_8, 1
  ret %buk_exit_290 %success

bb11:                                             ; preds = %bb2
  %load_76 = load %buk_type_214, ptr %local_7, align 8
  %call7 = call %buk_unit @__buk_9f86d081_a984972e7b3b491d10ec62ad71c01f17aa3587e36a51fdbe0a0a027a482526b8(%buk_type_214 %load_76)
  ret %buk_exit_290 { i1 true, i32 undef }

panic_dispatch_0:                                 ; preds = %bb0
  %invoke_failed = icmp eq i8 %invoke_tag, 1
  br i1 %invoke_failed, label %bb4, label %bb5
}

define private %buk_unit @__buk_9f86d081_179bf2e2f92c128c31d49228e946af0bc9dd645e95912cef1ece6de3bc975e47(%buk_type_209 %0) {
bb0:
  %local_1 = alloca %buk_type_209, align 8
  store %buk_type_209 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load %buk_type_209, ptr %local_1, align 8
  %field = extractvalue %buk_type_209 %load_1, 0
  %call = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %field)
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2
}

define private %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_211 %0) {
bb0:
  %local_1 = alloca %buk_type_211, align 8
  store %buk_type_211 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load %buk_type_211, ptr %local_1, align 8
  %field = extractvalue %buk_type_211 %load_1, 1
  %call = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %field)
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2
}

define private %buk_type_211 @__buk_9f86d081_df4c7f2574cf5094004c668d8d02c3fa3d5a4e89b2cfba97bc645fd5ad2cc7e7(ptr %0) {
bb0:
  %local_1 = alloca ptr, align 8
  store ptr %0, ptr %local_1, align 8
  %load_1 = load ptr, ptr %local_1, align 8
  %field = insertvalue %buk_type_211 { i32 2, ptr undef }, ptr %load_1, 1
  ret %buk_type_211 %field
}

define private %buk_exit_294 @__buk_9f86d081_dc77557e06130408cdb3d8e17f3e67c994d82d7af69da973d6395189ef846138(ptr %0) {
bb0:
  %local_4 = alloca i32, align 4
  %local_5 = alloca i32, align 4
  %checked_success_3 = alloca i32, align 4
  %refcount_success_4 = alloca ptr, align 8
  %load_1 = load %buk_type_211, ptr %0, align 8
  %field = extractvalue %buk_type_211 %load_1, 0
  store i32 %field, ptr %local_4, align 4
  %load_4 = load i32, ptr %local_4, align 4
  %le = icmp sle i32 %load_4, 0
  br i1 %le, label %bb1, label %bb2

bb1:                                              ; preds = %bb0
  ret %buk_exit_294 { i1 false, %buk_type_215 { i32 0, %buk_type_209 undef } }

bb2:                                              ; preds = %bb0
  br label %bb3

bb3:                                              ; preds = %bb2
  %load_11 = load %buk_type_211, ptr %0, align 8
  %field2 = extractvalue %buk_type_211 %load_11, 0
  store i32 %field2, ptr %local_5, align 4
  %load_5 = load i32, ptr %local_5, align 4
  %checked_sub = call { i32, i1 } @llvm.ssub.with.overflow.i32(i32 %load_5, i32 1)
  %checked_sub_value = extractvalue { i32, i1 } %checked_sub, 0
  store i32 %checked_sub_value, ptr %checked_success_3, align 4
  %checked_sub_overflow = extractvalue { i32, i1 } %checked_sub, 1
  br i1 %checked_sub_overflow, label %bb5, label %bb4

bb4:                                              ; preds = %bb3
  %invoke_success = load i32, ptr %checked_success_3, align 4
  %field_address = getelementptr inbounds nuw %buk_type_211, ptr %0, i32 0, i32 0
  store i32 %invoke_success, ptr %field_address, align 4
  %load_13 = load %buk_type_211, ptr %0, align 8
  %field4 = extractvalue %buk_type_211 %load_13, 1
  %shared_strong_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %field4, i32 0, i32 0
  br label %shared_strong_increment

bb5:                                              ; preds = %bb3
  ret %buk_exit_294 { i1 true, %buk_type_215 undef }

bb6:                                              ; preds = %shared_strong_complete
  %invoke_success5 = load ptr, ptr %refcount_success_4, align 8
  %field6 = insertvalue %buk_type_209 undef, ptr %invoke_success5, 0
  %payload = insertvalue %buk_type_215 { i32 1, %buk_type_209 undef }, %buk_type_209 %field6, 1
  %success = insertvalue %buk_exit_294 { i1 false, %buk_type_215 undef }, %buk_type_215 %payload, 1
  ret %buk_exit_294 %success

bb7:                                              ; preds = %shared_strong_overflow
  ret %buk_exit_294 { i1 true, %buk_type_215 undef }

shared_strong_increment:                          ; preds = %shared_strong_attempt, %bb4
  %1 = atomicrmw or ptr %shared_strong_address, i64 0 seq_cst, align 8
  %shared_strong_at_limit = icmp eq i64 %1, -1
  br i1 %shared_strong_at_limit, label %shared_strong_overflow, label %shared_strong_attempt

shared_strong_attempt:                            ; preds = %shared_strong_increment
  %shared_strong_next = add i64 %1, 1
  %2 = cmpxchg ptr %shared_strong_address, i64 %1, i64 %shared_strong_next seq_cst seq_cst, align 8
  %shared_strong_won = extractvalue { i64, i1 } %2, 1
  br i1 %shared_strong_won, label %shared_strong_complete, label %shared_strong_increment

shared_strong_overflow:                           ; preds = %shared_strong_increment
  br label %bb7

shared_strong_complete:                           ; preds = %shared_strong_attempt
  store ptr %field4, ptr %refcount_success_4, align 8
  br label %bb6
}

define private %buk_unit @__buk_9f86d081_3f43303d41a1f7b1b745ee91332ab3586594db986cc8a89507e78bd374c4e41f(%buk_type_209 %0) {
bb0:
  %local_1 = alloca %buk_type_209, align 8
  store %buk_type_209 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load %buk_type_209, ptr %local_1, align 8
  %call = call %buk_unit @__buk_9f86d081_179bf2e2f92c128c31d49228e946af0bc9dd645e95912cef1ece6de3bc975e47(%buk_type_209 %load_1)
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2
}

define private %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %0) {
bb0:
  %local_1 = alloca ptr, align 8
  store ptr %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load ptr, ptr %local_1, align 8
  %shared_release_strong_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 0
  %1 = atomicrmw sub ptr %shared_release_strong_address, i64 1 seq_cst, align 8
  %shared_release_last = icmp eq i64 %1, 1
  br i1 %shared_release_last, label %shared_release_payload, label %shared_release_complete

shared_release_payload:                           ; preds = %bb0
  %shared_release_payload_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 4
  %shared_release_payload_value = load %buk_type_208, ptr %shared_release_payload_address, align 4
  %shared_release_implicit_weak_weak_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 1
  %2 = atomicrmw sub ptr %shared_release_implicit_weak_weak_address, i64 1 seq_cst, align 8
  %shared_release_implicit_weak_last = icmp eq i64 %2, 1
  br i1 %shared_release_implicit_weak_last, label %shared_release_implicit_weak_free, label %shared_release_implicit_weak_complete

shared_release_complete:                          ; preds = %shared_release_implicit_weak_complete, %bb0
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2

shared_release_implicit_weak_free:                ; preds = %shared_release_payload
  %shared_release_implicit_weak_provider_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 2
  %shared_release_implicit_weak_provider = load i64, ptr %shared_release_implicit_weak_provider_address, align 8
  %shared_release_implicit_weak_context_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 3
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

define private %buk_unit @__buk_9f86d081_a984972e7b3b491d10ec62ad71c01f17aa3587e36a51fdbe0a0a027a482526b8(%buk_type_214 %0) {
bb0:
  %local_1 = alloca %buk_type_214, align 8
  store %buk_type_214 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %collection_cleanup_owner = load %buk_type_214, ptr %local_1, align 8
  %collection_cleanup_count = extractvalue %buk_type_214 %collection_cleanup_owner, 1
  %collection_cleanup_cursor = extractvalue %buk_type_214 %collection_cleanup_owner, 6
  %collection_cleanup_dispatch = extractvalue %buk_type_214 %collection_cleanup_owner, 5
  %collection_cleanup_function = inttoptr i64 %collection_cleanup_dispatch to ptr
  %collection_cleanup_empty = icmp eq i64 %collection_cleanup_count, 0
  br i1 %collection_cleanup_empty, label %collection_cleanup_done, label %collection_cleanup_loop

collection_cleanup_loop:                          ; preds = %collection_cleanup_policy_present, %bb0
  %collection_cleanup_remaining = phi i64 [ %collection_cleanup_count, %bb0 ], [ %collection_cleanup_next, %collection_cleanup_policy_present ]
  %collection_cleanup_next = sub i64 %collection_cleanup_remaining, 1
  %collection_cleanup_index = add i64 %collection_cleanup_cursor, %collection_cleanup_next
  %collection_cleanup_backing = extractvalue %buk_type_214 %collection_cleanup_owner, 0
  %collection_cleanup_element_address = getelementptr %buk_type_209, ptr %collection_cleanup_backing, i64 %collection_cleanup_index
  %collection_cleanup_element = load %buk_type_209, ptr %collection_cleanup_element_address, align 8
  %collection_cleanup_policy_zero = icmp eq i64 %collection_cleanup_dispatch, 0
  br i1 %collection_cleanup_policy_zero, label %collection_cleanup_policy_missing, label %collection_cleanup_policy_present

collection_cleanup_done:                          ; preds = %collection_cleanup_policy_present, %bb0
  %collection_cleanup_cleared = insertvalue %buk_type_214 %collection_cleanup_owner, i64 0, 1
  store %buk_type_214 %collection_cleanup_cleared, ptr %local_1, align 8
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %reclaim_owner = load %buk_type_214, ptr %local_1, align 8
  %reclaim_backing = extractvalue %buk_type_214 %reclaim_owner, 0
  %reclaim_count = extractvalue %buk_type_214 %reclaim_owner, 1
  %reclaim_cursor = extractvalue %buk_type_214 %reclaim_owner, 6
  %reclaim_provider = extractvalue %buk_type_214 %reclaim_owner, 3
  %reclaim_context = extractvalue %buk_type_214 %reclaim_owner, 4
  %reclaim_has_backing = icmp ne ptr %reclaim_backing, null
  br i1 %reclaim_has_backing, label %reclaim_allocated, label %reclaim_complete

collection_cleanup_policy_missing:                ; preds = %collection_cleanup_loop
  call void @buk.trap()
  unreachable

collection_cleanup_policy_present:                ; preds = %collection_cleanup_loop
  %1 = call %buk_unit %collection_cleanup_function(%buk_type_209 %collection_cleanup_element)
  %collection_cleanup_complete = icmp eq i64 %collection_cleanup_next, 0
  br i1 %collection_cleanup_complete, label %collection_cleanup_done, label %collection_cleanup_loop

reclaim_allocated:                                ; preds = %collection_cleanup_done
  %reclaim_element_empty = icmp eq i64 %reclaim_count, 0
  br i1 %reclaim_element_empty, label %reclaim_element_done, label %reclaim_element_element

reclaim_complete:                                 ; preds = %reclaim_reclaim_complete, %collection_cleanup_done
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2

reclaim_element_element:                          ; preds = %reclaim_policy_present, %reclaim_allocated
  %reclaim_element_offset = phi i64 [ 0, %reclaim_allocated ], [ %reclaim_element_next, %reclaim_policy_present ]
  %reclaim_element_index = add i64 %reclaim_cursor, %reclaim_element_offset
  %reclaim_element_address = getelementptr inbounds %buk_type_209, ptr %reclaim_backing, i64 %reclaim_element_index
  %reclaim_element_value = load %buk_type_209, ptr %reclaim_element_address, align 8
  %reclaim_dispatch = extractvalue %buk_type_214 %reclaim_owner, 5
  %reclaim_policy_zero = icmp eq i64 %reclaim_dispatch, 0
  br i1 %reclaim_policy_zero, label %reclaim_policy_missing, label %reclaim_policy_present

reclaim_element_done:                             ; preds = %reclaim_policy_present, %reclaim_allocated
  %reclaim_allocator_provider_present = icmp ne i64 %reclaim_provider, 0
  %reclaim_allocator_context_valid = icmp ne i64 %reclaim_context, 0
  %reclaim_allocator_valid = and i1 %reclaim_allocator_provider_present, %reclaim_allocator_context_valid
  br i1 %reclaim_allocator_valid, label %reclaim_allocator_authenticated, label %reclaim_allocator_rejected

reclaim_policy_missing:                           ; preds = %reclaim_element_element
  call void @buk.trap()
  unreachable

reclaim_policy_present:                           ; preds = %reclaim_element_element
  %reclaim_dispatch_function = inttoptr i64 %reclaim_dispatch to ptr
  %2 = call %buk_unit %reclaim_dispatch_function(%buk_type_209 %reclaim_element_value)
  %reclaim_element_next = add i64 %reclaim_element_offset, 1
  %reclaim_element_more = icmp ult i64 %reclaim_element_next, %reclaim_count
  br i1 %reclaim_element_more, label %reclaim_element_element, label %reclaim_element_done

reclaim_allocator_authenticated:                  ; preds = %reclaim_element_done
  %reclaim_allocator_provider = inttoptr i64 %reclaim_provider to ptr
  %reclaim_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider, i32 0, i32 0
  %reclaim_allocator_abi = load i64, ptr %reclaim_allocator_abi_address, align 8
  %reclaim_allocator_abi_matches = icmp eq i64 %reclaim_allocator_abi, 1
  br i1 %reclaim_allocator_abi_matches, label %reclaim_allocator_abi_valid, label %reclaim_allocator_abi_invalid

reclaim_allocator_rejected:                       ; preds = %reclaim_element_done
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
}

define private %buk_unit @__buk_9f86d081_0f9424f45dff03772644a16a64950a335f4680fd6bd3f7de113471e596f87720(ptr %0) {
bb0:
  %local_1 = alloca ptr, align 8
  store ptr %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load ptr, ptr %local_1, align 8
  %weak_release_weak_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 1
  %1 = atomicrmw sub ptr %weak_release_weak_address, i64 1 seq_cst, align 8
  %weak_release_last = icmp eq i64 %1, 1
  br i1 %weak_release_last, label %weak_release_free, label %weak_release_complete

weak_release_free:                                ; preds = %bb0
  %weak_release_provider_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 2
  %weak_release_provider = load i64, ptr %weak_release_provider_address, align 8
  %weak_release_context_address = getelementptr inbounds nuw %buk_shared_control_208, ptr %load_1, i32 0, i32 3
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

define private i1 @__buk_9f86d081_af170bc91dd372efb6ee6cb3b191608606368b99a357a5e22a9bbcf6177608f5(i32 %0, i32 %1) {
bb0:
  %local_1 = alloca i32, align 4
  store i32 %0, ptr %local_1, align 4
  %local_2 = alloca i32, align 4
  store i32 %1, ptr %local_2, align 4
  %local_4 = alloca i32, align 4
  %local_3 = alloca i1, align 1
  %load_1 = load i32, ptr %local_1, align 4
  store i32 %load_1, ptr %local_4, align 4
  %load_4 = load i32, ptr %local_4, align 4
  %load_2 = load i32, ptr %local_2, align 4
  %eq = icmp eq i32 %load_4, %load_2
  store i1 %eq, ptr %local_3, align 1
  %load_3 = load i1, ptr %local_3, align 1
  ret i1 %load_3
}

define private %buk_type_64 @__buk_9f86d081_bbe512ea166918172e7eb23b1c2140c3094bcd043fbf2042f47cdfaf5345daa0(i32 %0, %buk_type_64 %1) {
bb0:
  %local_1 = alloca i32, align 4
  store i32 %0, ptr %local_1, align 4
  %local_2 = alloca %buk_type_64, align 8
  store %buk_type_64 %1, ptr %local_2, align 4
  %local_4 = alloca %buk_type_64, align 8
  %local_3 = alloca %buk_type_64, align 8
  %load_2 = load %buk_type_64, ptr %local_2, align 4
  store %buk_type_64 %load_2, ptr %local_4, align 4
  %load_4 = load %buk_type_64, ptr %local_4, align 4
  %hash_repr = extractvalue %buk_type_64 %load_4, 0
  %load_1 = load i32, ptr %local_1, align 4
  %hash_add = add i32 %hash_repr, %load_1
  %hash_mix = mul i32 %hash_add, -1640531527
  %hash_state = insertvalue %buk_type_64 undef, i32 %hash_mix, 0
  store %buk_type_64 %hash_state, ptr %local_3, align 4
  %load_3 = load %buk_type_64, ptr %local_3, align 4
  ret %buk_type_64 %load_3
}

define private %buk_exit_301 @__buk_9f86d081_0b97e94893f613757fcbb28e47b52b3889b1ccfc3223d78855b7802238971857(ptr %0, i32 %1, %buk_captured_allocator %2) {
bb0:
  %local_2 = alloca i32, align 4
  store i32 %1, ptr %local_2, align 4
  %local_3 = alloca %buk_captured_allocator, align 8
  store %buk_captured_allocator %2, ptr %local_3, align 8
  %invoke_success_0 = alloca %buk_type_214, align 8
  %invoke_failure_0 = alloca i32, align 4
  %load_2 = load i32, ptr %local_2, align 4
  %load_3 = load %buk_captured_allocator, ptr %local_3, align 8
  %invoke_failure_panic = call %buk_exit_303 @__buk_9f86d081_bd0c9cf76526712e3c8500fc211937eb3cd5dbe790b532a47f5af285ace745e2(ptr %0, i32 %load_2, %buk_captured_allocator %load_3)
  %invoke_tag = extractvalue %buk_exit_303 %invoke_failure_panic, 0
  %invoke_success = extractvalue %buk_exit_303 %invoke_failure_panic, 1
  store %buk_type_214 %invoke_success, ptr %invoke_success_0, align 8
  %invoke_failure = extractvalue %buk_exit_303 %invoke_failure_panic, 2
  store i32 %invoke_failure, ptr %invoke_failure_0, align 4
  %invoke_succeeded = icmp eq i8 %invoke_tag, 0
  br i1 %invoke_succeeded, label %bb1, label %panic_dispatch_0

bb1:                                              ; preds = %bb0
  %invoke_success1 = load %buk_type_214, ptr %invoke_success_0, align 8
  %success = insertvalue %buk_exit_301 { i8 0, %buk_type_214 undef, i32 undef }, %buk_type_214 %invoke_success1, 1
  ret %buk_exit_301 %success

bb2:                                              ; preds = %panic_dispatch_0
  %invoke_failure2 = load i32, ptr %invoke_failure_0, align 4
  %failure = insertvalue %buk_exit_301 { i8 1, %buk_type_214 undef, i32 undef }, i32 %invoke_failure2, 2
  ret %buk_exit_301 %failure

bb3:                                              ; preds = %panic_dispatch_0
  ret %buk_exit_301 { i8 2, %buk_type_214 undef, i32 undef }

panic_dispatch_0:                                 ; preds = %bb0
  %invoke_failed = icmp eq i8 %invoke_tag, 1
  br i1 %invoke_failed, label %bb2, label %bb3
}

define private %buk_exit_303 @__buk_9f86d081_bd0c9cf76526712e3c8500fc211937eb3cd5dbe790b532a47f5af285ace745e2(ptr %0, i32 %1, %buk_captured_allocator %2) {
bb0:
  %local_2 = alloca i32, align 4
  store i32 %1, ptr %local_2, align 4
  %local_3 = alloca %buk_captured_allocator, align 8
  store %buk_captured_allocator %2, ptr %local_3, align 8
  %local_4 = alloca %buk_type_214, align 8
  %local_5 = alloca i1, align 1
  %invoke_success_0 = alloca %buk_type_214, align 8
  %invoke_failure_0 = alloca i32, align 4
  %invoke_success_4 = alloca %buk_unit, align 8
  %invoke_failure_4 = alloca i32, align 4
  %invoke_success_7 = alloca i1, align 1
  %load_3 = load %buk_captured_allocator, ptr %local_3, align 8
  %allocate_provider = extractvalue %buk_captured_allocator %load_3, 0
  %allocate_context = extractvalue %buk_captured_allocator %load_3, 1
  br i1 false, label %box_allocation_failed, label %box_allocate

bb1:                                              ; preds = %box_allocated
  %invoke_success = load %buk_type_214, ptr %invoke_success_0, align 8
  store %buk_type_214 %invoke_success, ptr %local_4, align 8
  store i1 true, ptr %local_5, align 1
  br label %bb3

bb2:                                              ; preds = %box_allocation_failed
  %invoke_failure = load i32, ptr %invoke_failure_0, align 4
  %failure = insertvalue %buk_exit_303 { i8 1, %buk_type_214 undef, i32 undef }, i32 %invoke_failure, 2
  ret %buk_exit_303 %failure

bb3:                                              ; preds = %bb9, %bb1
  %load_5 = load i1, ptr %local_5, align 1
  br i1 %load_5, label %bb4, label %bb6

bb4:                                              ; preds = %bb3
  %list_reserve_owner = load %buk_type_214, ptr %local_4, align 8
  %list_reserve_cursor = extractvalue %buk_type_214 %list_reserve_owner, 6
  %list_reserve_count = extractvalue %buk_type_214 %list_reserve_owner, 1
  %list_reserve_end = add i64 %list_reserve_cursor, %list_reserve_count
  %list_reserve_capacity = extractvalue %buk_type_214 %list_reserve_owner, 2
  %list_reserve_required = add i64 %list_reserve_end, 1
  %list_reserve_count_overflow = icmp ult i64 %list_reserve_required, %list_reserve_end
  %list_reserve_enough = icmp uge i64 %list_reserve_capacity, %list_reserve_required
  br i1 %list_reserve_count_overflow, label %list_reserve_failed, label %list_reserve_complete

bb5:                                              ; preds = %bb6
  %load_4 = load %buk_type_214, ptr %local_4, align 8
  %success = insertvalue %buk_exit_303 { i8 0, %buk_type_214 undef, i32 undef }, %buk_type_214 %load_4, 1
  ret %buk_exit_303 %success

bb6:                                              ; preds = %bb3
  br label %bb5

bb7:                                              ; preds = %list_reserve_resized_ok, %list_reserve_no_growth
  %invoke_success2 = load %buk_unit, ptr %invoke_success_4, align 1
  %invoke_panic = call %buk_exit_304 @__buk_9f86d081_13f204f89539c1839eec0de4a4f9c608dc2fd6c05f9c37b635e01714c0e622a1(ptr %0, ptr %local_4)
  %invoke_tag = extractvalue %buk_exit_304 %invoke_panic, 0
  %invoke_success3 = extractvalue %buk_exit_304 %invoke_panic, 1
  store i1 %invoke_success3, ptr %invoke_success_7, align 1
  %invoke_succeeded = icmp eq i1 %invoke_tag, false
  br i1 %invoke_succeeded, label %bb9, label %bb11

bb8:                                              ; preds = %list_reserve_failed
  %reclaim_owner = load %buk_type_214, ptr %local_4, align 8
  %reclaim_backing = extractvalue %buk_type_214 %reclaim_owner, 0
  %reclaim_count = extractvalue %buk_type_214 %reclaim_owner, 1
  %reclaim_cursor = extractvalue %buk_type_214 %reclaim_owner, 6
  %reclaim_provider = extractvalue %buk_type_214 %reclaim_owner, 3
  %reclaim_context = extractvalue %buk_type_214 %reclaim_owner, 4
  %reclaim_has_backing = icmp ne ptr %reclaim_backing, null
  br i1 %reclaim_has_backing, label %reclaim_allocated, label %reclaim_complete

bb9:                                              ; preds = %bb7
  %invoke_success6 = load i1, ptr %invoke_success_7, align 1
  store i1 %invoke_success6, ptr %local_5, align 1
  br label %bb3

bb11:                                             ; preds = %bb7
  %reclaim_owner7 = load %buk_type_214, ptr %local_4, align 8
  %reclaim_backing8 = extractvalue %buk_type_214 %reclaim_owner7, 0
  %reclaim_count9 = extractvalue %buk_type_214 %reclaim_owner7, 1
  %reclaim_cursor10 = extractvalue %buk_type_214 %reclaim_owner7, 6
  %reclaim_provider11 = extractvalue %buk_type_214 %reclaim_owner7, 3
  %reclaim_context12 = extractvalue %buk_type_214 %reclaim_owner7, 4
  %reclaim_has_backing15 = icmp ne ptr %reclaim_backing8, null
  br i1 %reclaim_has_backing15, label %reclaim_allocated13, label %reclaim_complete14

box_allocate:                                     ; preds = %bb0
  %allocate_allocator_provider_present = icmp ne i64 %allocate_provider, 0
  %allocate_allocator_context_valid = icmp ne i64 %allocate_context, 0
  %allocate_allocator_valid = and i1 %allocate_allocator_provider_present, %allocate_allocator_context_valid
  br i1 %allocate_allocator_valid, label %allocate_allocator_authenticated, label %allocate_allocator_rejected

box_allocated:                                    ; preds = %allocate_allocator_operation_present
  %storage_backing_value = insertvalue %buk_type_214 undef, ptr %allocate_backing, 0
  %list_count_value = insertvalue %buk_type_214 %storage_backing_value, i64 0, 1
  %list_capacity_value = insertvalue %buk_type_214 %list_count_value, i64 0, 2
  %storage_provider_value = insertvalue %buk_type_214 %list_capacity_value, i64 %allocate_provider, 3
  %storage_context_value = insertvalue %buk_type_214 %storage_provider_value, i64 %allocate_context, 4
  %list_discharge_value = insertvalue %buk_type_214 %storage_context_value, i64 ptrtoint (ptr @__buk_9f86d081_3f43303d41a1f7b1b745ee91332ab3586594db986cc8a89507e78bd374c4e41f to i64), 5
  %list_cursor_value = insertvalue %buk_type_214 %list_discharge_value, i64 0, 6
  store %buk_type_214 %list_cursor_value, ptr %invoke_success_0, align 8
  br label %bb1

box_allocation_failed:                            ; preds = %allocate_allocator_operation_present, %bb0
  store i32 1, ptr %invoke_failure_0, align 4
  br label %bb2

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
  %allocate_backing = call ptr %allocate_allocator_operation(i64 %allocate_context, i64 1, i64 8)
  %box_allocation_succeeded = icmp ne ptr %allocate_backing, null
  br i1 %box_allocation_succeeded, label %box_allocated, label %box_allocation_failed

allocate_allocator_operation_missing:             ; preds = %allocate_allocator_abi_valid
  call void @buk.trap()
  unreachable

list_reserve_complete:                            ; preds = %bb4
  br i1 %list_reserve_enough, label %list_reserve_no_growth, label %list_reserve_grow

list_reserve_grow:                                ; preds = %list_reserve_complete
  %list_reserve_can_double = icmp ule i64 %list_reserve_capacity, 9223372036854775807
  %list_reserve_doubled = mul i64 %list_reserve_capacity, 2
  %list_reserve_growth = select i1 %list_reserve_can_double, i64 %list_reserve_doubled, i64 %list_reserve_required
  %list_reserve_use_growth = icmp ugt i64 %list_reserve_growth, %list_reserve_required
  %list_reserve_capacity1 = select i1 %list_reserve_use_growth, i64 %list_reserve_growth, i64 %list_reserve_required
  %list_reserve_bytes_overflow = icmp ugt i64 %list_reserve_capacity1, 2305843009213693951
  br i1 %list_reserve_bytes_overflow, label %list_reserve_failed, label %list_reserve_resize

list_reserve_failed:                              ; preds = %list_reserve_allocator_operation_present, %list_reserve_grow, %bb4
  store i32 1, ptr %invoke_failure_4, align 4
  br label %bb8

list_reserve_no_growth:                           ; preds = %list_reserve_complete
  store %buk_unit undef, ptr %invoke_success_4, align 1
  br label %bb7

list_reserve_resize:                              ; preds = %list_reserve_grow
  %list_reserve_provider = extractvalue %buk_type_214 %list_reserve_owner, 3
  %list_reserve_context = extractvalue %buk_type_214 %list_reserve_owner, 4
  %list_reserve_backing = extractvalue %buk_type_214 %list_reserve_owner, 0
  %list_existing_bytes = mul i64 %list_reserve_capacity, 8
  %list_reserve_bytes = mul i64 %list_reserve_capacity1, 8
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
  %list_reserve_resized = call ptr %list_reserve_allocator_operation(i64 %list_reserve_context, ptr %list_reserve_backing, i64 %list_existing_bytes, i64 %list_reserve_bytes, i64 8)
  %list_reserve_succeeded = icmp ne ptr %list_reserve_resized, null
  br i1 %list_reserve_succeeded, label %list_reserve_resized_ok, label %list_reserve_failed

list_reserve_allocator_operation_missing:         ; preds = %list_reserve_allocator_abi_valid
  call void @buk.trap()
  unreachable

list_reserve_resized_ok:                          ; preds = %list_reserve_allocator_operation_present
  %list_reserve_backing_address = getelementptr inbounds nuw %buk_type_214, ptr %local_4, i32 0, i32 0
  store ptr %list_reserve_resized, ptr %list_reserve_backing_address, align 8
  %list_reserve_capacity_address = getelementptr inbounds nuw %buk_type_214, ptr %local_4, i32 0, i32 2
  store i64 %list_reserve_capacity1, ptr %list_reserve_capacity_address, align 8
  store %buk_unit undef, ptr %invoke_success_4, align 1
  br label %bb7

reclaim_allocated:                                ; preds = %bb8
  %reclaim_element_empty = icmp eq i64 %reclaim_count, 0
  br i1 %reclaim_element_empty, label %reclaim_element_done, label %reclaim_element_element

reclaim_complete:                                 ; preds = %reclaim_reclaim_complete, %bb8
  %invoke_failure4 = load i32, ptr %invoke_failure_4, align 4
  %failure5 = insertvalue %buk_exit_303 { i8 1, %buk_type_214 undef, i32 undef }, i32 %invoke_failure4, 2
  ret %buk_exit_303 %failure5

reclaim_element_element:                          ; preds = %reclaim_policy_present, %reclaim_allocated
  %reclaim_element_offset = phi i64 [ 0, %reclaim_allocated ], [ %reclaim_element_next, %reclaim_policy_present ]
  %reclaim_element_index = add i64 %reclaim_cursor, %reclaim_element_offset
  %reclaim_element_address = getelementptr inbounds %buk_type_209, ptr %reclaim_backing, i64 %reclaim_element_index
  %reclaim_element_value = load %buk_type_209, ptr %reclaim_element_address, align 8
  %reclaim_dispatch = extractvalue %buk_type_214 %reclaim_owner, 5
  %reclaim_policy_zero = icmp eq i64 %reclaim_dispatch, 0
  br i1 %reclaim_policy_zero, label %reclaim_policy_missing, label %reclaim_policy_present

reclaim_element_done:                             ; preds = %reclaim_policy_present, %reclaim_allocated
  %reclaim_allocator_provider_present = icmp ne i64 %reclaim_provider, 0
  %reclaim_allocator_context_valid = icmp ne i64 %reclaim_context, 0
  %reclaim_allocator_valid = and i1 %reclaim_allocator_provider_present, %reclaim_allocator_context_valid
  br i1 %reclaim_allocator_valid, label %reclaim_allocator_authenticated, label %reclaim_allocator_rejected

reclaim_policy_missing:                           ; preds = %reclaim_element_element
  call void @buk.trap()
  unreachable

reclaim_policy_present:                           ; preds = %reclaim_element_element
  %reclaim_dispatch_function = inttoptr i64 %reclaim_dispatch to ptr
  %3 = call %buk_unit %reclaim_dispatch_function(%buk_type_209 %reclaim_element_value)
  %reclaim_element_next = add i64 %reclaim_element_offset, 1
  %reclaim_element_more = icmp ult i64 %reclaim_element_next, %reclaim_count
  br i1 %reclaim_element_more, label %reclaim_element_element, label %reclaim_element_done

reclaim_allocator_authenticated:                  ; preds = %reclaim_element_done
  %reclaim_allocator_provider = inttoptr i64 %reclaim_provider to ptr
  %reclaim_allocator_abi_address = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider, i32 0, i32 0
  %reclaim_allocator_abi = load i64, ptr %reclaim_allocator_abi_address, align 8
  %reclaim_allocator_abi_matches = icmp eq i64 %reclaim_allocator_abi, 1
  br i1 %reclaim_allocator_abi_matches, label %reclaim_allocator_abi_valid, label %reclaim_allocator_abi_invalid

reclaim_allocator_rejected:                       ; preds = %reclaim_element_done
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

reclaim_allocated13:                              ; preds = %bb11
  %reclaim_element_empty18 = icmp eq i64 %reclaim_count9, 0
  br i1 %reclaim_element_empty18, label %reclaim_element_done17, label %reclaim_element_element16

reclaim_complete14:                               ; preds = %reclaim_reclaim_complete47, %bb11
  ret %buk_exit_303 { i8 2, %buk_type_214 undef, i32 undef }

reclaim_element_element16:                        ; preds = %reclaim_policy_present25, %reclaim_allocated13
  %reclaim_element_offset19 = phi i64 [ 0, %reclaim_allocated13 ], [ %reclaim_element_next28, %reclaim_policy_present25 ]
  %reclaim_element_index20 = add i64 %reclaim_cursor10, %reclaim_element_offset19
  %reclaim_element_address21 = getelementptr inbounds %buk_type_209, ptr %reclaim_backing8, i64 %reclaim_element_index20
  %reclaim_element_value22 = load %buk_type_209, ptr %reclaim_element_address21, align 8
  %reclaim_dispatch23 = extractvalue %buk_type_214 %reclaim_owner7, 5
  %reclaim_policy_zero26 = icmp eq i64 %reclaim_dispatch23, 0
  br i1 %reclaim_policy_zero26, label %reclaim_policy_missing24, label %reclaim_policy_present25

reclaim_element_done17:                           ; preds = %reclaim_policy_present25, %reclaim_allocated13
  %reclaim_allocator_provider_present32 = icmp ne i64 %reclaim_provider11, 0
  %reclaim_allocator_context_valid33 = icmp ne i64 %reclaim_context12, 0
  %reclaim_allocator_valid34 = and i1 %reclaim_allocator_provider_present32, %reclaim_allocator_context_valid33
  br i1 %reclaim_allocator_valid34, label %reclaim_allocator_authenticated30, label %reclaim_allocator_rejected31

reclaim_policy_missing24:                         ; preds = %reclaim_element_element16
  call void @buk.trap()
  unreachable

reclaim_policy_present25:                         ; preds = %reclaim_element_element16
  %reclaim_dispatch_function27 = inttoptr i64 %reclaim_dispatch23 to ptr
  %4 = call %buk_unit %reclaim_dispatch_function27(%buk_type_209 %reclaim_element_value22)
  %reclaim_element_next28 = add i64 %reclaim_element_offset19, 1
  %reclaim_element_more29 = icmp ult i64 %reclaim_element_next28, %reclaim_count9
  br i1 %reclaim_element_more29, label %reclaim_element_element16, label %reclaim_element_done17

reclaim_allocator_authenticated30:                ; preds = %reclaim_element_done17
  %reclaim_allocator_provider35 = inttoptr i64 %reclaim_provider11 to ptr
  %reclaim_allocator_abi_address36 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider35, i32 0, i32 0
  %reclaim_allocator_abi37 = load i64, ptr %reclaim_allocator_abi_address36, align 8
  %reclaim_allocator_abi_matches40 = icmp eq i64 %reclaim_allocator_abi37, 1
  br i1 %reclaim_allocator_abi_matches40, label %reclaim_allocator_abi_valid38, label %reclaim_allocator_abi_invalid39

reclaim_allocator_rejected31:                     ; preds = %reclaim_element_done17
  call void @buk.trap()
  unreachable

reclaim_allocator_abi_valid38:                    ; preds = %reclaim_allocator_authenticated30
  %reclaim_allocator_operation_address41 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider35, i32 0, i32 3
  %reclaim_allocator_operation42 = load ptr, ptr %reclaim_allocator_operation_address41, align 8
  %reclaim_allocator_operation_valid45 = icmp ne ptr %reclaim_allocator_operation42, null
  br i1 %reclaim_allocator_operation_valid45, label %reclaim_allocator_operation_present43, label %reclaim_allocator_operation_missing44

reclaim_allocator_abi_invalid39:                  ; preds = %reclaim_allocator_authenticated30
  call void @buk.trap()
  unreachable

reclaim_allocator_operation_present43:            ; preds = %reclaim_allocator_abi_valid38
  %reclaim_reclaimed46 = call i1 %reclaim_allocator_operation42(i64 %reclaim_context12, ptr %reclaim_backing8)
  br i1 %reclaim_reclaimed46, label %reclaim_reclaim_complete47, label %reclaim_reclaim_failed48

reclaim_allocator_operation_missing44:            ; preds = %reclaim_allocator_abi_valid38
  call void @buk.trap()
  unreachable

reclaim_reclaim_complete47:                       ; preds = %reclaim_allocator_operation_present43
  br label %reclaim_complete14

reclaim_reclaim_failed48:                         ; preds = %reclaim_allocator_operation_present43
  call void @buk.trap()
  unreachable
}

define private %buk_exit_304 @__buk_9f86d081_13f204f89539c1839eec0de4a4f9c608dc2fd6c05f9c37b635e01714c0e622a1(ptr %0, ptr %1) {
bb0:
  %local_4 = alloca %buk_type_215, align 8
  %local_5 = alloca i1, align 1
  %local_3 = alloca i1, align 1
  %local_7 = alloca i1, align 1
  %local_6 = alloca %buk_type_209, align 8
  %invoke_success_0 = alloca %buk_type_215, align 8
  %checked_success_9 = alloca %buk_unit, align 8
  %invoke_panic = call %buk_exit_294 @__buk_9f86d081_dc77557e06130408cdb3d8e17f3e67c994d82d7af69da973d6395189ef846138(ptr %0)
  %invoke_tag = extractvalue %buk_exit_294 %invoke_panic, 0
  %invoke_success = extractvalue %buk_exit_294 %invoke_panic, 1
  store %buk_type_215 %invoke_success, ptr %invoke_success_0, align 8
  %invoke_succeeded = icmp eq i1 %invoke_tag, false
  br i1 %invoke_succeeded, label %bb1, label %bb3

bb1:                                              ; preds = %bb0
  %invoke_success1 = load %buk_type_215, ptr %invoke_success_0, align 8
  store %buk_type_215 %invoke_success1, ptr %local_4, align 8
  %load_4 = load %buk_type_215, ptr %local_4, align 8
  %tag = extractvalue %buk_type_215 %load_4, 0
  %case = icmp eq i32 %tag, 0
  br i1 %case, label %bb8, label %bb6

bb3:                                              ; preds = %bb0
  ret %buk_exit_304 { i1 true, i1 undef }

bb4:                                              ; preds = %bb13, %bb5
  %load_5 = load i1, ptr %local_5, align 1
  store i1 %load_5, ptr %local_3, align 1
  %load_3 = load i1, ptr %local_3, align 1
  %success = insertvalue %buk_exit_304 { i1 false, i1 undef }, i1 %load_3, 1
  ret %buk_exit_304 %success

bb5:                                              ; preds = %bb7
  store i1 false, ptr %local_5, align 1
  br label %bb4

bb6:                                              ; preds = %bb1
  %load_42 = load %buk_type_215, ptr %local_4, align 8
  %tag3 = extractvalue %buk_type_215 %load_42, 0
  %case4 = icmp eq i32 %tag3, 1
  br i1 %case4, label %bb12, label %bb10

bb7:                                              ; preds = %bb8
  %load_45 = load %buk_type_215, ptr %local_4, align 8
  br label %bb5

bb8:                                              ; preds = %bb1
  br label %bb7

bb9:                                              ; preds = %bb11
  %list_add_owner = load %buk_type_214, ptr %1, align 8
  %list_add_count = extractvalue %buk_type_214 %list_add_owner, 1
  %list_add_cursor = extractvalue %buk_type_214 %list_add_owner, 6
  %list_add_count6 = extractvalue %buk_type_214 %list_add_owner, 1
  %list_add_end = add i64 %list_add_cursor, %list_add_count6
  %list_add_capacity = extractvalue %buk_type_214 %list_add_owner, 2
  %load_6 = load %buk_type_209, ptr %local_6, align 8
  %list_add_reserved = icmp ult i64 %list_add_end, %list_add_capacity
  br i1 %list_add_reserved, label %list_add_in_bounds, label %list_add_overflow

bb10:                                             ; preds = %bb6
  unreachable

bb11:                                             ; preds = %bb12
  %load_47 = load %buk_type_215, ptr %local_4, align 8
  %payload = extractvalue %buk_type_215 %load_47, 1
  store %buk_type_209 %payload, ptr %local_6, align 8
  %load_48 = load %buk_type_215, ptr %local_4, align 8
  br label %bb9

bb12:                                             ; preds = %bb6
  br label %bb11

bb13:                                             ; preds = %list_add_in_bounds
  %invoke_success9 = load %buk_unit, ptr %checked_success_9, align 1
  store i1 true, ptr %local_7, align 1
  %load_7 = load i1, ptr %local_7, align 1
  store i1 %load_7, ptr %local_5, align 1
  br label %bb4

bb14:                                             ; preds = %list_add_discharge
  ret %buk_exit_304 { i1 true, i1 undef }

list_add_in_bounds:                               ; preds = %bb9
  %list_add_address = extractvalue %buk_type_214 %list_add_owner, 0
  %list_add_element = getelementptr %buk_type_209, ptr %list_add_address, i64 %list_add_end
  store %buk_type_209 %load_6, ptr %list_add_element, align 8
  %list_add_next = add i64 %list_add_count, 1
  %list_add_count_address = getelementptr inbounds nuw %buk_type_214, ptr %1, i32 0, i32 1
  store i64 %list_add_next, ptr %list_add_count_address, align 8
  store %buk_unit zeroinitializer, ptr %checked_success_9, align 1
  br label %bb13

list_add_overflow:                                ; preds = %bb9
  %list_add_dispatch = extractvalue %buk_type_214 %list_add_owner, 5
  %list_add_policy_zero = icmp eq i64 %list_add_dispatch, 0
  br i1 %list_add_policy_zero, label %list_add_policy_missing, label %list_add_policy_present

list_add_discharge:                               ; preds = %list_add_policy_present
  %list_add_discharge_function = inttoptr i64 %list_add_dispatch to ptr
  %2 = call %buk_unit %list_add_discharge_function(%buk_type_209 %load_6)
  br label %bb14

list_add_policy_missing:                          ; preds = %list_add_overflow
  call void @buk.trap()
  unreachable

list_add_policy_present:                          ; preds = %list_add_overflow
  br label %list_add_discharge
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

declare i32 @oracle_observe(ptr)

; Function Attrs: nocallback nofree nosync nounwind speculatable willreturn memory(none)
declare { i32, i1 } @llvm.sadd.with.overflow.i32(i32, i32) #0

; Function Attrs: nocallback nofree nosync nounwind speculatable willreturn memory(none)
declare { i32, i1 } @llvm.ssub.with.overflow.i32(i32, i32) #0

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
  %main = call %buk_exit_290 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d(%buk_captured_allocator %system_allocator)
  %process_status = alloca i32, align 4
  %main_tag = extractvalue %buk_exit_290 %main, 0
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
  %main_success = extractvalue %buk_exit_290 %main, 1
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
