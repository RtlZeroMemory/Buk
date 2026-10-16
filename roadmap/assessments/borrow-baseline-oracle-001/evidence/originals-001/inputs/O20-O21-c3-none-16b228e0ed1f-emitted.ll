; ModuleID = 'Main'
source_filename = "Main"
target datalayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
target triple = "x86_64-pc-windows-msvc"

%buk_system_allocator_context = type { ptr, i64 }
%buk_async_frame_header = type { i8, i32, ptr, ptr, ptr, i32, i32, i32, ptr, ptr, ptr, i32, i8, i8 }
%buk_async_scheduler = type { ptr, i64, i64, ptr, i64, i64, i64, i64, i8, i8, i8, i64 }
%buk_exit_278 = type { i1, i1 }
%buk_type_140 = type { ptr }
%buk_unit = type {}
%buk_type_144 = type { ptr, i64, i64, i64, i64, i64, i64 }
%buk_exit_279 = type { i1, i1 }
%buk_type_145 = type { i32, %buk_type_140 }
%buk_exit_285 = type { i1, %buk_type_145 }
%buk_exit_280 = type { i8, %buk_type_144, i32 }
%buk_captured_allocator = type { i64, i64 }
%buk_type_139 = type { i32 }
%buk_type_142 = type { i32, ptr }
%buk_shared_control_139 = type { i64, i64, i64, i64, %buk_type_139 }
%buk_exit_281 = type { i1, i32 }
%buk_type_64 = type { i32 }

@__buk_runtime_instrumentation_none = constant i8 1
@__buk_async_abi_9c2293f1981be2610b4c674506d62dfdea467add763aed47a22b27b27931e7be = external global i8
@__buk_abi_requirements = private constant [1 x ptr] [ptr @__buk_async_abi_9c2293f1981be2610b4c674506d62dfdea467add763aed47a22b27b27931e7be]
@llvm.used = appending global [1 x ptr] [ptr @__buk_abi_requirements], section "llvm.metadata"
@__buk_process_argument_count = global i64 0
@__buk_process_argument_values = global ptr null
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

define private ptr @buk_system_allocator_allocate(i64 %0, i64 %1, i64 %2) {
entry:
  %system_allocate_context = inttoptr i64 %0 to ptr
  %system_allocate_heap_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_allocate_context, i32 0, i32 0
  %system_allocate_heap = load ptr, ptr %system_allocate_heap_address, align 8
  %system_allocate_outstanding_address = getelementptr inbounds nuw %buk_system_allocator_context, ptr %system_allocate_context, i32 0, i32 1
  %system_allocate_backing = call ptr @HeapAlloc(ptr %system_allocate_heap, i32 0, i64 %1)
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
  %system_resize_backing = call ptr @HeapReAlloc(ptr %system_resize_heap, i32 0, ptr %1, i64 %3)
  ret ptr %system_resize_backing

missing:                                          ; preds = %entry
  %system_resize_allocated = call ptr @HeapAlloc(ptr %system_resize_heap, i32 0, i64 %3)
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
  %heap_released = call i32 @HeapFree(ptr %system_reclaim_heap, i32 0, ptr %1)
  %heap_free_accepted = icmp ne i32 %heap_released, 0
  br i1 %heap_free_accepted, label %heap_free_succeeded, label %heap_free_failed

system_reclaim_allocator_unbalanced:              ; preds = %entry
  call void @buk.trap()
  unreachable

heap_free_succeeded:                              ; preds = %system_reclaim_allocator_counted
  %system_reclaim_allocator_outstanding_next = sub i64 %system_reclaim_allocator_outstanding, 1
  store i64 %system_reclaim_allocator_outstanding_next, ptr %system_reclaim_outstanding_address, align 8
  ret i1 true

heap_free_failed:                                 ; preds = %system_reclaim_allocator_counted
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
  %scratch_backing = getelementptr inbounds i8, ptr %scratch_base, i64 %scratch_aligned_cursor
  ret ptr %scratch_backing

rejected:                                         ; preds = %entry
  ret ptr null
}

define private ptr @buk_scratch_allocator_resize(i64 %0, ptr %1, i64 %2, i64 %3, i64 %4) {
entry:
  %scratch_resize_reuses = icmp ule i64 %3, %2
  br i1 %scratch_resize_reuses, label %reuse, label %replace

reuse:                                            ; preds = %entry
  ret ptr %1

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

define private %buk_exit_278 @__buk_9f86d081_c8934a9ff0b1552869fc74308a416fd1a3520610a232cd93f9b01d4b706f0a44(ptr %0, %buk_type_140 %1) {
bb0:
  %local_2 = alloca %buk_type_140, align 8
  store %buk_type_140 %1, ptr %local_2, align 8
  %local_3 = alloca i1, align 1
  %checked_success_0 = alloca %buk_unit, align 8
  %list_add_owner = load %buk_type_144, ptr %0, align 8
  %list_add_count = extractvalue %buk_type_144 %list_add_owner, 1
  %list_add_cursor = extractvalue %buk_type_144 %list_add_owner, 6
  %list_add_count1 = extractvalue %buk_type_144 %list_add_owner, 1
  %list_add_end = add i64 %list_add_cursor, %list_add_count1
  %list_add_capacity = extractvalue %buk_type_144 %list_add_owner, 2
  %load_2 = load %buk_type_140, ptr %local_2, align 8
  %list_add_reserved = icmp ult i64 %list_add_end, %list_add_capacity
  br i1 %list_add_reserved, label %list_add_in_bounds, label %list_add_overflow

bb1:                                              ; preds = %list_add_in_bounds
  %invoke_success = load %buk_unit, ptr %checked_success_0, align 1
  store i1 true, ptr %local_3, align 1
  %load_3 = load i1, ptr %local_3, align 1
  %success = insertvalue %buk_exit_278 { i1 false, i1 undef }, i1 %load_3, 1
  ret %buk_exit_278 %success

bb2:                                              ; preds = %list_add_discharge
  ret %buk_exit_278 { i1 true, i1 undef }

list_add_in_bounds:                               ; preds = %bb0
  %list_add_address = extractvalue %buk_type_144 %list_add_owner, 0
  %list_add_element = getelementptr %buk_type_140, ptr %list_add_address, i64 %list_add_end
  store %buk_type_140 %load_2, ptr %list_add_element, align 8
  %list_add_next = add i64 %list_add_count, 1
  %list_add_count_address = getelementptr inbounds nuw %buk_type_144, ptr %0, i32 0, i32 1
  store i64 %list_add_next, ptr %list_add_count_address, align 8
  store %buk_unit zeroinitializer, ptr %checked_success_0, align 1
  br label %bb1

list_add_overflow:                                ; preds = %bb0
  %list_add_dispatch = extractvalue %buk_type_144 %list_add_owner, 5
  %list_add_policy_zero = icmp eq i64 %list_add_dispatch, 0
  br i1 %list_add_policy_zero, label %list_add_policy_missing, label %list_add_policy_present

list_add_discharge:                               ; preds = %list_add_policy_present
  %list_add_discharge_function = inttoptr i64 %list_add_dispatch to ptr
  %2 = call %buk_unit %list_add_discharge_function(%buk_type_140 %load_2)
  br label %bb2

list_add_policy_missing:                          ; preds = %list_add_overflow
  call void @buk.trap()
  unreachable

list_add_policy_present:                          ; preds = %list_add_overflow
  br label %list_add_discharge
}

define private %buk_exit_279 @__buk_9f86d081_0a9cee940640011cdf2062cb2ab2dd34be0cf330e6dad509904798c74ee9255b(ptr %0, ptr %1) {
bb0:
  %local_4 = alloca %buk_type_145, align 8
  %local_5 = alloca i1, align 1
  %local_6 = alloca i1, align 1
  %local_3 = alloca %buk_type_140, align 8
  %invoke_success_0 = alloca %buk_type_145, align 8
  %invoke_success_8 = alloca i1, align 1
  %invoke_panic = call %buk_exit_285 @__buk_9f86d081_dc77557e06130408cdb3d8e17f3e67c994d82d7af69da973d6395189ef846138(ptr %0)
  %invoke_tag = extractvalue %buk_exit_285 %invoke_panic, 0
  %invoke_success = extractvalue %buk_exit_285 %invoke_panic, 1
  store %buk_type_145 %invoke_success, ptr %invoke_success_0, align 8
  %invoke_succeeded = icmp eq i1 %invoke_tag, false
  br i1 %invoke_succeeded, label %bb1, label %bb2

bb1:                                              ; preds = %bb0
  %invoke_success1 = load %buk_type_145, ptr %invoke_success_0, align 8
  store %buk_type_145 %invoke_success1, ptr %local_4, align 8
  %load_4 = load %buk_type_145, ptr %local_4, align 8
  %tag = extractvalue %buk_type_145 %load_4, 0
  %case = icmp eq i32 %tag, 0
  br i1 %case, label %bb7, label %bb5

bb2:                                              ; preds = %bb0
  ret %buk_exit_279 { i1 true, i1 undef }

bb3:                                              ; preds = %bb12, %bb4
  %load_5 = load i1, ptr %local_5, align 1
  store i1 %load_5, ptr %local_6, align 1
  %load_6 = load i1, ptr %local_6, align 1
  %success = insertvalue %buk_exit_279 { i1 false, i1 undef }, i1 %load_6, 1
  ret %buk_exit_279 %success

bb4:                                              ; preds = %bb6
  store i1 false, ptr %local_5, align 1
  br label %bb3

bb5:                                              ; preds = %bb1
  %load_42 = load %buk_type_145, ptr %local_4, align 8
  %tag3 = extractvalue %buk_type_145 %load_42, 0
  %case4 = icmp eq i32 %tag3, 1
  br i1 %case4, label %bb11, label %bb9

bb6:                                              ; preds = %bb7
  %load_45 = load %buk_type_145, ptr %local_4, align 8
  br label %bb4

bb7:                                              ; preds = %bb1
  br label %bb6

bb8:                                              ; preds = %bb10
  %load_3 = load %buk_type_140, ptr %local_3, align 8
  %invoke_panic6 = call %buk_exit_278 @__buk_9f86d081_c8934a9ff0b1552869fc74308a416fd1a3520610a232cd93f9b01d4b706f0a44(ptr %1, %buk_type_140 %load_3)
  %invoke_tag7 = extractvalue %buk_exit_278 %invoke_panic6, 0
  %invoke_success8 = extractvalue %buk_exit_278 %invoke_panic6, 1
  store i1 %invoke_success8, ptr %invoke_success_8, align 1
  %invoke_succeeded9 = icmp eq i1 %invoke_tag7, false
  br i1 %invoke_succeeded9, label %bb12, label %bb13

bb9:                                              ; preds = %bb5
  unreachable

bb10:                                             ; preds = %bb11
  %load_410 = load %buk_type_145, ptr %local_4, align 8
  %payload = extractvalue %buk_type_145 %load_410, 1
  store %buk_type_140 %payload, ptr %local_3, align 8
  %load_411 = load %buk_type_145, ptr %local_4, align 8
  br label %bb8

bb11:                                             ; preds = %bb5
  br label %bb10

bb12:                                             ; preds = %bb8
  %invoke_success12 = load i1, ptr %invoke_success_8, align 1
  store i1 %invoke_success12, ptr %local_5, align 1
  br label %bb3

bb13:                                             ; preds = %bb8
  ret %buk_exit_279 { i1 true, i1 undef }
}

define private %buk_exit_280 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204(i32 %0, %buk_captured_allocator %1) {
bb0:
  %scratch_panic_flag = alloca i1, align 1
  store i1 false, ptr %scratch_panic_flag, align 1
  %scratch_3_backing = alloca [256 x i8], align 1
  %scratch_3_context = alloca { ptr, i64, i64 }, align 8
  %local_1 = alloca i32, align 4
  store i32 %0, ptr %local_1, align 4
  %local_2 = alloca %buk_captured_allocator, align 8
  store %buk_captured_allocator %1, ptr %local_2, align 8
  %local_3 = alloca %buk_captured_allocator, align 8
  %local_9 = alloca %buk_type_139, align 8
  %local_4 = alloca ptr, align 8
  %local_5 = alloca %buk_type_142, align 8
  %local_6 = alloca %buk_type_144, align 8
  %local_7 = alloca i1, align 1
  %local_8 = alloca %buk_type_144, align 8
  %invoke_success_0 = alloca ptr, align 8
  %invoke_failure_0 = alloca i32, align 4
  %refcount_success_1 = alloca ptr, align 8
  %invoke_success_3 = alloca %buk_type_144, align 8
  %invoke_failure_3 = alloca i32, align 4
  %invoke_success_8 = alloca %buk_unit, align 8
  %invoke_failure_8 = alloca i32, align 4
  %invoke_success_11 = alloca i1, align 1
  %scratch_base_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 0
  store ptr %scratch_3_backing, ptr %scratch_base_address, align 8
  %scratch_capacity_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 1
  store i64 256, ptr %scratch_capacity_address, align 8
  %scratch_cursor_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_3_context, i32 0, i32 2
  store i64 0, ptr %scratch_cursor_address, align 8
  %scratch_context_word = ptrtoint ptr %scratch_3_context to i64
  %scratch_allocator_context = insertvalue %buk_captured_allocator { i64 ptrtoint (ptr @buk_scratch_allocator_provider to i64), i64 undef }, i64 %scratch_context_word, 1
  store %buk_captured_allocator %scratch_allocator_context, ptr %local_3, align 8
  store %buk_type_139 { i32 40 }, ptr %local_9, align 4
  %load_9 = load %buk_type_139, ptr %local_9, align 4
  %load_3 = load %buk_captured_allocator, ptr %local_3, align 8
  %allocate_provider = extractvalue %buk_captured_allocator %load_3, 0
  %allocate_context = extractvalue %buk_captured_allocator %load_3, 1
  br i1 false, label %box_allocation_failed, label %box_allocate

bb1:                                              ; preds = %box_allocated
  %invoke_success = load ptr, ptr %invoke_success_0, align 8
  store ptr %invoke_success, ptr %local_4, align 8
  %load_4 = load ptr, ptr %local_4, align 8
  %shared_strong_address1 = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_4, i32 0, i32 0
  br label %shared_strong_increment

bb2:                                              ; preds = %box_allocation_failed
  %scratch_panicked = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked, label %scratch_capacity_panic, label %typed_failure

bb3:                                              ; preds = %shared_strong_complete
  %invoke_success2 = load ptr, ptr %refcount_success_1, align 8
  %call = call %buk_type_142 @__buk_9f86d081_df4c7f2574cf5094004c668d8d02c3fa3d5a4e89b2cfba97bc645fd5ad2cc7e7(ptr %invoke_success2)
  store %buk_type_142 %call, ptr %local_5, align 8
  %load_2 = load %buk_captured_allocator, ptr %local_2, align 8
  %allocate_provider3 = extractvalue %buk_captured_allocator %load_2, 0
  %allocate_context4 = extractvalue %buk_captured_allocator %load_2, 1
  br i1 false, label %box_allocation_failed7, label %box_allocate5

bb4:                                              ; preds = %shared_strong_overflow
  %load_429 = load ptr, ptr %local_4, align 8
  %call30 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_429)
  ret %buk_exit_280 { i8 2, %buk_type_144 undef, i32 undef }

bb5:                                              ; preds = %box_allocated6
  %invoke_success31 = load %buk_type_144, ptr %invoke_success_3, align 8
  store %buk_type_144 %invoke_success31, ptr %local_6, align 8
  store i1 true, ptr %local_7, align 1
  br label %bb7

bb6:                                              ; preds = %box_allocation_failed7
  %load_5 = load %buk_type_142, ptr %local_5, align 8
  %call32 = call %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_142 %load_5)
  %load_433 = load ptr, ptr %local_4, align 8
  %call34 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_433)
  %scratch_panicked37 = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked37, label %scratch_capacity_panic36, label %typed_failure35

bb7:                                              ; preds = %bb13, %bb5
  %load_7 = load i1, ptr %local_7, align 1
  br i1 %load_7, label %bb8, label %bb10

bb8:                                              ; preds = %bb7
  %list_reserve_owner = load %buk_type_144, ptr %local_6, align 8
  %list_reserve_cursor = extractvalue %buk_type_144 %list_reserve_owner, 6
  %list_reserve_count = extractvalue %buk_type_144 %list_reserve_owner, 1
  %list_reserve_end = add i64 %list_reserve_cursor, %list_reserve_count
  %list_reserve_capacity = extractvalue %buk_type_144 %list_reserve_owner, 2
  %list_reserve_required = add i64 %list_reserve_end, 1
  %list_reserve_count_overflow = icmp ult i64 %list_reserve_required, %list_reserve_end
  %list_reserve_enough = icmp uge i64 %list_reserve_capacity, %list_reserve_required
  br i1 %list_reserve_count_overflow, label %list_reserve_failed, label %list_reserve_complete

bb9:                                              ; preds = %bb10
  %load_6 = load %buk_type_144, ptr %local_6, align 8
  store %buk_type_144 %load_6, ptr %local_8, align 8
  %load_542 = load %buk_type_142, ptr %local_5, align 8
  %call43 = call %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_142 %load_542)
  %load_444 = load ptr, ptr %local_4, align 8
  %call45 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_444)
  %load_8 = load %buk_type_144, ptr %local_8, align 8
  %success = insertvalue %buk_exit_280 { i8 0, %buk_type_144 undef, i32 undef }, %buk_type_144 %load_8, 1
  ret %buk_exit_280 %success

bb10:                                             ; preds = %bb7
  br label %bb9

bb11:                                             ; preds = %list_reserve_resized_ok, %list_reserve_no_growth
  %invoke_success46 = load %buk_unit, ptr %invoke_success_8, align 1
  %invoke_panic = call %buk_exit_279 @__buk_9f86d081_0a9cee940640011cdf2062cb2ab2dd34be0cf330e6dad509904798c74ee9255b(ptr %local_5, ptr %local_6)
  %invoke_tag = extractvalue %buk_exit_279 %invoke_panic, 0
  %invoke_success47 = extractvalue %buk_exit_279 %invoke_panic, 1
  store i1 %invoke_success47, ptr %invoke_success_11, align 1
  %invoke_succeeded = icmp eq i1 %invoke_tag, false
  br i1 %invoke_succeeded, label %bb13, label %bb14

bb12:                                             ; preds = %list_reserve_failed
  %load_648 = load %buk_type_144, ptr %local_6, align 8
  %call49 = call %buk_unit @__buk_9f86d081_a984972e7b3b491d10ec62ad71c01f17aa3587e36a51fdbe0a0a027a482526b8(%buk_type_144 %load_648)
  %load_550 = load %buk_type_142, ptr %local_5, align 8
  %call51 = call %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_142 %load_550)
  %load_452 = load ptr, ptr %local_4, align 8
  %call53 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_452)
  %scratch_panicked56 = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked56, label %scratch_capacity_panic55, label %typed_failure54

bb13:                                             ; preds = %bb11
  %invoke_success59 = load i1, ptr %invoke_success_11, align 1
  store i1 %invoke_success59, ptr %local_7, align 1
  br label %bb7

bb14:                                             ; preds = %bb11
  %load_660 = load %buk_type_144, ptr %local_6, align 8
  %call61 = call %buk_unit @__buk_9f86d081_a984972e7b3b491d10ec62ad71c01f17aa3587e36a51fdbe0a0a027a482526b8(%buk_type_144 %load_660)
  %load_562 = load %buk_type_142, ptr %local_5, align 8
  %call63 = call %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_142 %load_562)
  %load_464 = load ptr, ptr %local_4, align 8
  %call65 = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %load_464)
  ret %buk_exit_280 { i8 2, %buk_type_144 undef, i32 undef }

box_allocate:                                     ; preds = %bb0
  %allocate_allocator_provider_present = icmp ne i64 %allocate_provider, 0
  %allocate_allocator_context_valid = icmp ne i64 %allocate_context, 0
  %allocate_allocator_valid = and i1 %allocate_allocator_provider_present, %allocate_allocator_context_valid
  br i1 %allocate_allocator_valid, label %allocate_allocator_authenticated, label %allocate_allocator_rejected

box_allocated:                                    ; preds = %allocate_allocator_operation_present
  %shared_strong_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %allocate_backing, i32 0, i32 0
  store i64 1, ptr %shared_strong_address, align 8
  %shared_weak_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %allocate_backing, i32 0, i32 1
  store i64 1, ptr %shared_weak_address, align 8
  %shared_provider_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %allocate_backing, i32 0, i32 2
  store i64 %allocate_provider, ptr %shared_provider_address, align 8
  %shared_context_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %allocate_backing, i32 0, i32 3
  store i64 %allocate_context, ptr %shared_context_address, align 8
  %shared_payload_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %allocate_backing, i32 0, i32 4
  store %buk_type_139 %load_9, ptr %shared_payload_address, align 4
  store ptr %allocate_backing, ptr %invoke_success_0, align 8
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

shared_strong_increment:                          ; preds = %shared_strong_attempt, %bb1
  %2 = atomicrmw or ptr %shared_strong_address1, i64 0 seq_cst, align 8
  %shared_strong_at_limit = icmp eq i64 %2, -1
  br i1 %shared_strong_at_limit, label %shared_strong_overflow, label %shared_strong_attempt

shared_strong_attempt:                            ; preds = %shared_strong_increment
  %shared_strong_next = add i64 %2, 1
  %3 = cmpxchg ptr %shared_strong_address1, i64 %2, i64 %shared_strong_next seq_cst seq_cst, align 8
  %shared_strong_won = extractvalue { i64, i1 } %3, 1
  br i1 %shared_strong_won, label %shared_strong_complete, label %shared_strong_increment

shared_strong_overflow:                           ; preds = %shared_strong_increment
  br label %bb4

shared_strong_complete:                           ; preds = %shared_strong_attempt
  store ptr %load_4, ptr %refcount_success_1, align 8
  br label %bb3

typed_failure:                                    ; preds = %bb2
  %invoke_failure = load i32, ptr %invoke_failure_0, align 4
  %failure = insertvalue %buk_exit_280 { i8 1, %buk_type_144 undef, i32 undef }, i32 %invoke_failure, 2
  ret %buk_exit_280 %failure

scratch_capacity_panic:                           ; preds = %bb2
  ret %buk_exit_280 { i8 2, %buk_type_144 undef, i32 undef }

box_allocate5:                                    ; preds = %bb3
  %allocate_allocator_provider_present10 = icmp ne i64 %allocate_provider3, 0
  %allocate_allocator_context_valid11 = icmp ne i64 %allocate_context4, 0
  %allocate_allocator_valid12 = and i1 %allocate_allocator_provider_present10, %allocate_allocator_context_valid11
  br i1 %allocate_allocator_valid12, label %allocate_allocator_authenticated8, label %allocate_allocator_rejected9

box_allocated6:                                   ; preds = %allocate_allocator_operation_present21
  %storage_backing_value = insertvalue %buk_type_144 undef, ptr %allocate_backing24, 0
  %list_count_value = insertvalue %buk_type_144 %storage_backing_value, i64 0, 1
  %list_capacity_value = insertvalue %buk_type_144 %list_count_value, i64 0, 2
  %storage_provider_value = insertvalue %buk_type_144 %list_capacity_value, i64 %allocate_provider3, 3
  %storage_context_value = insertvalue %buk_type_144 %storage_provider_value, i64 %allocate_context4, 4
  %list_discharge_value = insertvalue %buk_type_144 %storage_context_value, i64 ptrtoint (ptr @__buk_9f86d081_3f43303d41a1f7b1b745ee91332ab3586594db986cc8a89507e78bd374c4e41f to i64), 5
  %list_cursor_value = insertvalue %buk_type_144 %list_discharge_value, i64 0, 6
  store %buk_type_144 %list_cursor_value, ptr %invoke_success_3, align 8
  br label %bb5

box_allocation_failed7:                           ; preds = %allocate_allocator_operation_present21, %bb3
  store i32 1, ptr %invoke_failure_3, align 4
  br label %bb6

allocate_allocator_authenticated8:                ; preds = %box_allocate5
  %allocate_allocator_provider13 = inttoptr i64 %allocate_provider3 to ptr
  %allocate_allocator_abi_address14 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %allocate_allocator_provider13, i32 0, i32 0
  %allocate_allocator_abi15 = load i64, ptr %allocate_allocator_abi_address14, align 8
  %allocate_allocator_abi_matches18 = icmp eq i64 %allocate_allocator_abi15, 1
  br i1 %allocate_allocator_abi_matches18, label %allocate_allocator_abi_valid16, label %allocate_allocator_abi_invalid17

allocate_allocator_rejected9:                     ; preds = %box_allocate5
  call void @buk.trap()
  unreachable

allocate_allocator_abi_valid16:                   ; preds = %allocate_allocator_authenticated8
  %allocate_allocator_operation_address19 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %allocate_allocator_provider13, i32 0, i32 1
  %allocate_allocator_operation20 = load ptr, ptr %allocate_allocator_operation_address19, align 8
  %allocate_allocator_operation_valid23 = icmp ne ptr %allocate_allocator_operation20, null
  br i1 %allocate_allocator_operation_valid23, label %allocate_allocator_operation_present21, label %allocate_allocator_operation_missing22

allocate_allocator_abi_invalid17:                 ; preds = %allocate_allocator_authenticated8
  call void @buk.trap()
  unreachable

allocate_allocator_operation_present21:           ; preds = %allocate_allocator_abi_valid16
  %allocate_backing24 = call ptr %allocate_allocator_operation20(i64 %allocate_context4, i64 1, i64 8)
  %allocate_uses_scratch25 = icmp eq i64 %allocate_provider3, ptrtoint (ptr @buk_scratch_allocator_provider to i64)
  %allocate_exhausted26 = icmp eq ptr %allocate_backing24, null
  %scratch_capacity_exhausted27 = and i1 %allocate_uses_scratch25, %allocate_exhausted26
  store i1 %scratch_capacity_exhausted27, ptr %scratch_panic_flag, align 1
  %box_allocation_succeeded28 = icmp ne ptr %allocate_backing24, null
  br i1 %box_allocation_succeeded28, label %box_allocated6, label %box_allocation_failed7

allocate_allocator_operation_missing22:           ; preds = %allocate_allocator_abi_valid16
  call void @buk.trap()
  unreachable

typed_failure35:                                  ; preds = %bb6
  %invoke_failure38 = load i32, ptr %invoke_failure_3, align 4
  %failure39 = insertvalue %buk_exit_280 { i8 1, %buk_type_144 undef, i32 undef }, i32 %invoke_failure38, 2
  ret %buk_exit_280 %failure39

scratch_capacity_panic36:                         ; preds = %bb6
  ret %buk_exit_280 { i8 2, %buk_type_144 undef, i32 undef }

list_reserve_complete:                            ; preds = %bb8
  br i1 %list_reserve_enough, label %list_reserve_no_growth, label %list_reserve_grow

list_reserve_grow:                                ; preds = %list_reserve_complete
  %list_reserve_can_double = icmp ule i64 %list_reserve_capacity, 9223372036854775807
  %list_reserve_doubled = mul i64 %list_reserve_capacity, 2
  %list_reserve_growth = select i1 %list_reserve_can_double, i64 %list_reserve_doubled, i64 %list_reserve_required
  %list_reserve_use_growth = icmp ugt i64 %list_reserve_growth, %list_reserve_required
  %list_reserve_capacity40 = select i1 %list_reserve_use_growth, i64 %list_reserve_growth, i64 %list_reserve_required
  %list_reserve_bytes_overflow = icmp ugt i64 %list_reserve_capacity40, 2305843009213693951
  br i1 %list_reserve_bytes_overflow, label %list_reserve_failed, label %list_reserve_resize

list_reserve_failed:                              ; preds = %list_reserve_allocator_operation_present, %list_reserve_grow, %bb8
  store i32 1, ptr %invoke_failure_8, align 4
  br label %bb12

list_reserve_no_growth:                           ; preds = %list_reserve_complete
  store %buk_unit undef, ptr %invoke_success_8, align 1
  br label %bb11

list_reserve_resize:                              ; preds = %list_reserve_grow
  %list_reserve_provider = extractvalue %buk_type_144 %list_reserve_owner, 3
  %list_reserve_context = extractvalue %buk_type_144 %list_reserve_owner, 4
  %list_reserve_backing = extractvalue %buk_type_144 %list_reserve_owner, 0
  %list_existing_bytes = mul i64 %list_reserve_capacity, 8
  %list_reserve_bytes = mul i64 %list_reserve_capacity40, 8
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
  %resize_uses_scratch = icmp eq i64 %list_reserve_provider, ptrtoint (ptr @buk_scratch_allocator_provider to i64)
  %resize_exhausted = icmp eq ptr %list_reserve_resized, null
  %scratch_capacity_exhausted41 = and i1 %resize_uses_scratch, %resize_exhausted
  store i1 %scratch_capacity_exhausted41, ptr %scratch_panic_flag, align 1
  %list_reserve_succeeded = icmp ne ptr %list_reserve_resized, null
  br i1 %list_reserve_succeeded, label %list_reserve_resized_ok, label %list_reserve_failed

list_reserve_allocator_operation_missing:         ; preds = %list_reserve_allocator_abi_valid
  call void @buk.trap()
  unreachable

list_reserve_resized_ok:                          ; preds = %list_reserve_allocator_operation_present
  %list_reserve_backing_address = getelementptr inbounds nuw %buk_type_144, ptr %local_6, i32 0, i32 0
  store ptr %list_reserve_resized, ptr %list_reserve_backing_address, align 8
  %list_reserve_capacity_address = getelementptr inbounds nuw %buk_type_144, ptr %local_6, i32 0, i32 2
  store i64 %list_reserve_capacity40, ptr %list_reserve_capacity_address, align 8
  store %buk_unit undef, ptr %invoke_success_8, align 1
  br label %bb11

typed_failure54:                                  ; preds = %bb12
  %invoke_failure57 = load i32, ptr %invoke_failure_8, align 4
  %failure58 = insertvalue %buk_exit_280 { i8 1, %buk_type_144 undef, i32 undef }, i32 %invoke_failure57, 2
  ret %buk_exit_280 %failure58

scratch_capacity_panic55:                         ; preds = %bb12
  ret %buk_exit_280 { i8 2, %buk_type_144 undef, i32 undef }
}

define private %buk_exit_281 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d(%buk_captured_allocator %0) {
bb0:
  %local_1 = alloca %buk_captured_allocator, align 8
  store %buk_captured_allocator %0, ptr %local_1, align 8
  %local_2 = alloca i32, align 4
  %local_6 = alloca %buk_type_144, align 8
  %local_3 = alloca i32, align 4
  %local_9 = alloca i32, align 4
  %local_4 = alloca i32, align 4
  %local_7 = alloca %buk_type_144, align 8
  %local_8 = alloca i32, align 4
  %invoke_success_0 = alloca %buk_type_144, align 8
  %invoke_failure_0 = alloca i32, align 4
  store i32 0, ptr %local_2, align 4
  %load_2 = load i32, ptr %local_2, align 4
  store i32 %load_2, ptr %local_9, align 4
  %load_9 = load i32, ptr %local_9, align 4
  %load_1 = load %buk_captured_allocator, ptr %local_1, align 8
  %invoke_failure_panic = call %buk_exit_280 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204(i32 %load_9, %buk_captured_allocator %load_1)
  %invoke_tag = extractvalue %buk_exit_280 %invoke_failure_panic, 0
  %invoke_success = extractvalue %buk_exit_280 %invoke_failure_panic, 1
  store %buk_type_144 %invoke_success, ptr %invoke_success_0, align 8
  %invoke_failure = extractvalue %buk_exit_280 %invoke_failure_panic, 2
  store i32 %invoke_failure, ptr %invoke_failure_0, align 4
  %invoke_succeeded = icmp eq i8 %invoke_tag, 0
  br i1 %invoke_succeeded, label %bb3, label %panic_dispatch_0

bb1:                                              ; preds = %bb4
  %load_3 = load i32, ptr %local_3, align 4
  store i32 %load_3, ptr %local_4, align 4
  br label %bb9

bb2:                                              ; preds = %bb3
  %load_6 = load %buk_type_144, ptr %local_6, align 8
  store %buk_type_144 %load_6, ptr %local_7, align 8
  store i32 42, ptr %local_8, align 4
  %load_7 = load %buk_type_144, ptr %local_7, align 8
  %call = call %buk_unit @__buk_9f86d081_a984972e7b3b491d10ec62ad71c01f17aa3587e36a51fdbe0a0a027a482526b8(%buk_type_144 %load_7)
  %load_8 = load i32, ptr %local_8, align 4
  %success = insertvalue %buk_exit_281 { i1 false, i32 undef }, i32 %load_8, 1
  ret %buk_exit_281 %success

bb3:                                              ; preds = %bb0
  %invoke_success1 = load %buk_type_144, ptr %invoke_success_0, align 8
  store %buk_type_144 %invoke_success1, ptr %local_6, align 8
  br label %bb2

bb4:                                              ; preds = %panic_dispatch_0
  %invoke_failure2 = load i32, ptr %invoke_failure_0, align 4
  store i32 %invoke_failure2, ptr %local_3, align 4
  br label %bb1

bb5:                                              ; preds = %panic_dispatch_0
  ret %buk_exit_281 { i1 true, i32 undef }

bb7:                                              ; preds = %bb9
  call void @buk.trap()
  unreachable

bb9:                                              ; preds = %bb1
  br label %bb7

panic_dispatch_0:                                 ; preds = %bb0
  %invoke_failed = icmp eq i8 %invoke_tag, 1
  br i1 %invoke_failed, label %bb4, label %bb5
}

define private %buk_unit @__buk_9f86d081_179bf2e2f92c128c31d49228e946af0bc9dd645e95912cef1ece6de3bc975e47(%buk_type_140 %0) {
bb0:
  %local_1 = alloca %buk_type_140, align 8
  store %buk_type_140 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load %buk_type_140, ptr %local_1, align 8
  %field = extractvalue %buk_type_140 %load_1, 0
  %call = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %field)
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2
}

define private %buk_unit @__buk_9f86d081_682ffb0302f15c11804a0d0763e2a07711e39acf5e633802491d95a09727202c(%buk_type_142 %0) {
bb0:
  %local_1 = alloca %buk_type_142, align 8
  store %buk_type_142 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load %buk_type_142, ptr %local_1, align 8
  %field = extractvalue %buk_type_142 %load_1, 1
  %call = call %buk_unit @__buk_9f86d081_095cfac03342a0888a8b3cb363946296f94422a0cbc3cbaee91f98d4d6cdb90c(ptr %field)
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2
}

define private %buk_type_142 @__buk_9f86d081_df4c7f2574cf5094004c668d8d02c3fa3d5a4e89b2cfba97bc645fd5ad2cc7e7(ptr %0) {
bb0:
  %local_1 = alloca ptr, align 8
  store ptr %0, ptr %local_1, align 8
  %load_1 = load ptr, ptr %local_1, align 8
  %field = insertvalue %buk_type_142 { i32 2, ptr undef }, ptr %load_1, 1
  ret %buk_type_142 %field
}

define private %buk_exit_285 @__buk_9f86d081_dc77557e06130408cdb3d8e17f3e67c994d82d7af69da973d6395189ef846138(ptr %0) {
bb0:
  %local_4 = alloca i32, align 4
  %local_5 = alloca i32, align 4
  %checked_success_3 = alloca i32, align 4
  %refcount_success_4 = alloca ptr, align 8
  %load_1 = load %buk_type_142, ptr %0, align 8
  %field = extractvalue %buk_type_142 %load_1, 0
  store i32 %field, ptr %local_4, align 4
  %load_4 = load i32, ptr %local_4, align 4
  %le = icmp sle i32 %load_4, 0
  br i1 %le, label %bb1, label %bb2

bb1:                                              ; preds = %bb0
  ret %buk_exit_285 { i1 false, %buk_type_145 { i32 0, %buk_type_140 undef } }

bb2:                                              ; preds = %bb0
  br label %bb3

bb3:                                              ; preds = %bb2
  %load_11 = load %buk_type_142, ptr %0, align 8
  %field2 = extractvalue %buk_type_142 %load_11, 0
  store i32 %field2, ptr %local_5, align 4
  %load_5 = load i32, ptr %local_5, align 4
  %checked_sub = call { i32, i1 } @llvm.ssub.with.overflow.i32(i32 %load_5, i32 1)
  %checked_sub_value = extractvalue { i32, i1 } %checked_sub, 0
  store i32 %checked_sub_value, ptr %checked_success_3, align 4
  %checked_sub_overflow = extractvalue { i32, i1 } %checked_sub, 1
  br i1 %checked_sub_overflow, label %bb5, label %bb4

bb4:                                              ; preds = %bb3
  %invoke_success = load i32, ptr %checked_success_3, align 4
  %field_address = getelementptr inbounds nuw %buk_type_142, ptr %0, i32 0, i32 0
  store i32 %invoke_success, ptr %field_address, align 4
  %load_13 = load %buk_type_142, ptr %0, align 8
  %field4 = extractvalue %buk_type_142 %load_13, 1
  %shared_strong_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %field4, i32 0, i32 0
  br label %shared_strong_increment

bb5:                                              ; preds = %bb3
  ret %buk_exit_285 { i1 true, %buk_type_145 undef }

bb6:                                              ; preds = %shared_strong_complete
  %invoke_success5 = load ptr, ptr %refcount_success_4, align 8
  %field6 = insertvalue %buk_type_140 undef, ptr %invoke_success5, 0
  %payload = insertvalue %buk_type_145 { i32 1, %buk_type_140 undef }, %buk_type_140 %field6, 1
  %success = insertvalue %buk_exit_285 { i1 false, %buk_type_145 undef }, %buk_type_145 %payload, 1
  ret %buk_exit_285 %success

bb7:                                              ; preds = %shared_strong_overflow
  ret %buk_exit_285 { i1 true, %buk_type_145 undef }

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

define private %buk_unit @__buk_9f86d081_3f43303d41a1f7b1b745ee91332ab3586594db986cc8a89507e78bd374c4e41f(%buk_type_140 %0) {
bb0:
  %local_1 = alloca %buk_type_140, align 8
  store %buk_type_140 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %load_1 = load %buk_type_140, ptr %local_1, align 8
  %call = call %buk_unit @__buk_9f86d081_179bf2e2f92c128c31d49228e946af0bc9dd645e95912cef1ece6de3bc975e47(%buk_type_140 %load_1)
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
  %shared_release_strong_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 0
  %1 = atomicrmw sub ptr %shared_release_strong_address, i64 1 seq_cst, align 8
  %shared_release_last = icmp eq i64 %1, 1
  br i1 %shared_release_last, label %shared_release_payload, label %shared_release_complete

shared_release_payload:                           ; preds = %bb0
  %shared_release_payload_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 4
  %shared_release_payload_value = load %buk_type_139, ptr %shared_release_payload_address, align 4
  %shared_release_implicit_weak_weak_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 1
  %2 = atomicrmw sub ptr %shared_release_implicit_weak_weak_address, i64 1 seq_cst, align 8
  %shared_release_implicit_weak_last = icmp eq i64 %2, 1
  br i1 %shared_release_implicit_weak_last, label %shared_release_implicit_weak_free, label %shared_release_implicit_weak_complete

shared_release_complete:                          ; preds = %shared_release_implicit_weak_complete, %bb0
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %load_2 = load %buk_unit, ptr %local_2, align 1
  ret %buk_unit %load_2

shared_release_implicit_weak_free:                ; preds = %shared_release_payload
  %shared_release_implicit_weak_provider_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 2
  %shared_release_implicit_weak_provider = load i64, ptr %shared_release_implicit_weak_provider_address, align 8
  %shared_release_implicit_weak_context_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 3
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

define private %buk_unit @__buk_9f86d081_a984972e7b3b491d10ec62ad71c01f17aa3587e36a51fdbe0a0a027a482526b8(%buk_type_144 %0) {
bb0:
  %local_1 = alloca %buk_type_144, align 8
  store %buk_type_144 %0, ptr %local_1, align 8
  %local_2 = alloca %buk_unit, align 8
  %collection_cleanup_owner = load %buk_type_144, ptr %local_1, align 8
  %collection_cleanup_count = extractvalue %buk_type_144 %collection_cleanup_owner, 1
  %collection_cleanup_cursor = extractvalue %buk_type_144 %collection_cleanup_owner, 6
  %collection_cleanup_dispatch = extractvalue %buk_type_144 %collection_cleanup_owner, 5
  %collection_cleanup_function = inttoptr i64 %collection_cleanup_dispatch to ptr
  %collection_cleanup_empty = icmp eq i64 %collection_cleanup_count, 0
  br i1 %collection_cleanup_empty, label %collection_cleanup_done, label %collection_cleanup_loop

collection_cleanup_loop:                          ; preds = %collection_cleanup_policy_present, %bb0
  %collection_cleanup_remaining = phi i64 [ %collection_cleanup_count, %bb0 ], [ %collection_cleanup_next, %collection_cleanup_policy_present ]
  %collection_cleanup_next = sub i64 %collection_cleanup_remaining, 1
  %collection_cleanup_index = add i64 %collection_cleanup_cursor, %collection_cleanup_next
  %collection_cleanup_backing = extractvalue %buk_type_144 %collection_cleanup_owner, 0
  %collection_cleanup_element_address = getelementptr %buk_type_140, ptr %collection_cleanup_backing, i64 %collection_cleanup_index
  %collection_cleanup_element = load %buk_type_140, ptr %collection_cleanup_element_address, align 8
  %collection_cleanup_policy_zero = icmp eq i64 %collection_cleanup_dispatch, 0
  br i1 %collection_cleanup_policy_zero, label %collection_cleanup_policy_missing, label %collection_cleanup_policy_present

collection_cleanup_done:                          ; preds = %collection_cleanup_policy_present, %bb0
  %collection_cleanup_cleared = insertvalue %buk_type_144 %collection_cleanup_owner, i64 0, 1
  store %buk_type_144 %collection_cleanup_cleared, ptr %local_1, align 8
  store %buk_unit zeroinitializer, ptr %local_2, align 1
  %reclaim_owner = load %buk_type_144, ptr %local_1, align 8
  %reclaim_backing = extractvalue %buk_type_144 %reclaim_owner, 0
  %reclaim_count = extractvalue %buk_type_144 %reclaim_owner, 1
  %reclaim_cursor = extractvalue %buk_type_144 %reclaim_owner, 6
  %reclaim_provider = extractvalue %buk_type_144 %reclaim_owner, 3
  %reclaim_context = extractvalue %buk_type_144 %reclaim_owner, 4
  %reclaim_has_backing = icmp ne ptr %reclaim_backing, null
  br i1 %reclaim_has_backing, label %reclaim_allocated, label %reclaim_complete

collection_cleanup_policy_missing:                ; preds = %collection_cleanup_loop
  call void @buk.trap()
  unreachable

collection_cleanup_policy_present:                ; preds = %collection_cleanup_loop
  %1 = call %buk_unit %collection_cleanup_function(%buk_type_140 %collection_cleanup_element)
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
  %reclaim_element_address = getelementptr inbounds %buk_type_140, ptr %reclaim_backing, i64 %reclaim_element_index
  %reclaim_element_value = load %buk_type_140, ptr %reclaim_element_address, align 8
  %reclaim_dispatch = extractvalue %buk_type_144 %reclaim_owner, 5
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
  %2 = call %buk_unit %reclaim_dispatch_function(%buk_type_140 %reclaim_element_value)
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
  %weak_release_weak_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 1
  %1 = atomicrmw sub ptr %weak_release_weak_address, i64 1 seq_cst, align 8
  %weak_release_last = icmp eq i64 %1, 1
  br i1 %weak_release_last, label %weak_release_free, label %weak_release_complete

weak_release_free:                                ; preds = %bb0
  %weak_release_provider_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 2
  %weak_release_provider = load i64, ptr %weak_release_provider_address, align 8
  %weak_release_context_address = getelementptr inbounds nuw %buk_shared_control_139, ptr %load_1, i32 0, i32 3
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
  %main = call %buk_exit_281 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d(%buk_captured_allocator %system_allocator)
  %process_status = alloca i32, align 4
  %main_tag = extractvalue %buk_exit_281 %main, 0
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
  %main_success = extractvalue %buk_exit_281 %main, 1
  store i32 %main_success, ptr %process_status, align 4
  br label %teardown

escaped:                                          ; preds = %arguments_valid
  store i32 101, ptr %process_status, align 4
  br label %teardown

storage_balanced:                                 ; preds = %teardown
  %process_status_value = load i32, ptr %process_status, align 4
  call void @ExitProcess(i32 %process_status_value)
  unreachable

storage_leaked:                                   ; preds = %teardown
  call void @buk.trap()
  unreachable
}

attributes #0 = { nocallback nofree nosync nounwind speculatable willreturn memory(none) }
