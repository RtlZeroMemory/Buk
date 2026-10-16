; ModuleID = 'Main'
source_filename = "Main"
target datalayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
target triple = "x86_64-pc-windows-msvc"

%buk_system_allocator_context = type { ptr, i64 }
%buk_async_frame_header = type { i8, i32, ptr, ptr, ptr, i32, i32, i32, ptr, ptr, ptr, i32, i8, i8 }
%buk_async_scheduler = type { ptr, i64, i64, ptr, i64, i64, i64, i64, i8, i8, i8, i64 }
%buk_type_137 = type { ptr, i64, i64 }
%buk_exit_279 = type { i8, i32, i32 }
%buk_captured_allocator = type { i64, i64 }
%buk_type_143 = type { ptr, i64, i64, i64, i64, i64, i64 }
%buk_unit = type {}
%buk_exit_280 = type { i1, i32 }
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

define private i32 @__buk_9f86d081_6b0aecb4d9c258acb56f1cc2f75d0fccd64c8c9fd0fe1cc6440cb32ade3bdcd4(%buk_type_137 %0) {
bb0:
  %local_1 = alloca %buk_type_137, align 8
  store %buk_type_137 %0, ptr %local_1, align 8
  %local_2 = alloca i32, align 4
  %load_1 = load %buk_type_137, ptr %local_1, align 8
  %box_view = extractvalue %buk_type_137 %load_1, 0
  %view_read = load i32, ptr %box_view, align 4
  store i32 %view_read, ptr %local_2, align 4
  %reclaim_owner = load %buk_type_137, ptr %local_1, align 8
  %reclaim_backing = extractvalue %buk_type_137 %reclaim_owner, 0
  %reclaim_provider = extractvalue %buk_type_137 %reclaim_owner, 1
  %reclaim_context = extractvalue %buk_type_137 %reclaim_owner, 2
  %reclaim_has_backing = icmp ne ptr %reclaim_backing, null
  br i1 %reclaim_has_backing, label %reclaim_allocated, label %reclaim_complete

reclaim_allocated:                                ; preds = %bb0
  %reclaim_allocator_provider_present = icmp ne i64 %reclaim_provider, 0
  %reclaim_allocator_context_valid = icmp ne i64 %reclaim_context, 0
  %reclaim_allocator_valid = and i1 %reclaim_allocator_provider_present, %reclaim_allocator_context_valid
  br i1 %reclaim_allocator_valid, label %reclaim_allocator_authenticated, label %reclaim_allocator_rejected

reclaim_complete:                                 ; preds = %reclaim_reclaim_complete, %bb0
  %load_2 = load i32, ptr %local_2, align 4
  ret i32 %load_2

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
}

define private %buk_exit_279 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204() {
bb0:
  %scratch_panic_flag = alloca i1, align 1
  store i1 false, ptr %scratch_panic_flag, align 1
  %scratch_1_backing = alloca [28 x i8], align 1
  %scratch_1_context = alloca { ptr, i64, i64 }, align 8
  %local_1 = alloca %buk_captured_allocator, align 8
  %local_2 = alloca %buk_type_143, align 8
  %local_3 = alloca i32, align 4
  %invoke_success_0 = alloca %buk_type_143, align 8
  %invoke_failure_0 = alloca i32, align 4
  %checked_success_1 = alloca %buk_unit, align 8
  %invoke_success_3 = alloca %buk_unit, align 8
  %invoke_failure_3 = alloca i32, align 4
  %invoke_success_5 = alloca %buk_unit, align 8
  %invoke_failure_5 = alloca i32, align 4
  %scratch_base_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_1_context, i32 0, i32 0
  store ptr %scratch_1_backing, ptr %scratch_base_address, align 8
  %scratch_capacity_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_1_context, i32 0, i32 1
  store i64 28, ptr %scratch_capacity_address, align 8
  %scratch_cursor_address = getelementptr inbounds nuw { ptr, i64, i64 }, ptr %scratch_1_context, i32 0, i32 2
  store i64 0, ptr %scratch_cursor_address, align 8
  %scratch_context_word = ptrtoint ptr %scratch_1_context to i64
  %scratch_allocator_context = insertvalue %buk_captured_allocator { i64 ptrtoint (ptr @buk_scratch_allocator_provider to i64), i64 undef }, i64 %scratch_context_word, 1
  store %buk_captured_allocator %scratch_allocator_context, ptr %local_1, align 8
  %load_1 = load %buk_captured_allocator, ptr %local_1, align 8
  %allocate_provider = extractvalue %buk_captured_allocator %load_1, 0
  %allocate_context = extractvalue %buk_captured_allocator %load_1, 1
  br i1 false, label %box_allocation_failed, label %box_allocate

bb1:                                              ; preds = %box_allocated
  %invoke_success = load %buk_type_143, ptr %invoke_success_0, align 8
  store %buk_type_143 %invoke_success, ptr %local_2, align 8
  %list_add_owner = load %buk_type_143, ptr %local_2, align 8
  %list_add_count = extractvalue %buk_type_143 %list_add_owner, 1
  %list_add_cursor = extractvalue %buk_type_143 %list_add_owner, 6
  %list_add_count1 = extractvalue %buk_type_143 %list_add_owner, 1
  %list_add_end = add i64 %list_add_cursor, %list_add_count1
  %list_add_capacity = extractvalue %buk_type_143 %list_add_owner, 2
  %list_add_reserved = icmp ult i64 %list_add_end, %list_add_capacity
  br i1 %list_add_reserved, label %list_add_in_bounds, label %list_add_overflow

bb2:                                              ; preds = %box_allocation_failed
  %scratch_panicked = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked, label %scratch_capacity_panic, label %typed_failure

bb3:                                              ; preds = %list_add_in_bounds
  %invoke_success2 = load %buk_unit, ptr %checked_success_1, align 1
  %list_reserve_owner = load %buk_type_143, ptr %local_2, align 8
  %list_reserve_cursor = extractvalue %buk_type_143 %list_reserve_owner, 6
  %list_reserve_count = extractvalue %buk_type_143 %list_reserve_owner, 1
  %list_reserve_end = add i64 %list_reserve_cursor, %list_reserve_count
  %list_reserve_capacity = extractvalue %buk_type_143 %list_reserve_owner, 2
  %list_reserve_required = add i64 %list_reserve_end, 1
  %list_reserve_count_overflow = icmp ult i64 %list_reserve_required, %list_reserve_end
  %list_reserve_enough = icmp uge i64 %list_reserve_capacity, %list_reserve_required
  br i1 %list_reserve_count_overflow, label %list_reserve_failed, label %list_reserve_complete

bb4:                                              ; preds = %list_add_discharge, %list_add_overflow
  %reclaim_owner = load %buk_type_143, ptr %local_2, align 8
  %reclaim_backing = extractvalue %buk_type_143 %reclaim_owner, 0
  %reclaim_count = extractvalue %buk_type_143 %reclaim_owner, 1
  %reclaim_cursor = extractvalue %buk_type_143 %reclaim_owner, 6
  %reclaim_provider = extractvalue %buk_type_143 %reclaim_owner, 3
  %reclaim_context = extractvalue %buk_type_143 %reclaim_owner, 4
  %reclaim_has_backing = icmp ne ptr %reclaim_backing, null
  br i1 %reclaim_has_backing, label %reclaim_allocated, label %reclaim_complete

bb5:                                              ; preds = %list_reserve_resized_ok, %list_reserve_no_growth
  %invoke_success5 = load %buk_unit, ptr %invoke_success_3, align 1
  %list_reserve_owner6 = load %buk_type_143, ptr %local_2, align 8
  %list_reserve_cursor7 = extractvalue %buk_type_143 %list_reserve_owner6, 6
  %list_reserve_count8 = extractvalue %buk_type_143 %list_reserve_owner6, 1
  %list_reserve_end9 = add i64 %list_reserve_cursor7, %list_reserve_count8
  %list_reserve_capacity10 = extractvalue %buk_type_143 %list_reserve_owner6, 2
  %list_reserve_required11 = add i64 %list_reserve_end9, 2
  %list_reserve_count_overflow12 = icmp ult i64 %list_reserve_required11, %list_reserve_end9
  %list_reserve_enough13 = icmp uge i64 %list_reserve_capacity10, %list_reserve_required11
  br i1 %list_reserve_count_overflow12, label %list_reserve_failed16, label %list_reserve_complete14

bb6:                                              ; preds = %list_reserve_failed
  %reclaim_owner54 = load %buk_type_143, ptr %local_2, align 8
  %reclaim_backing55 = extractvalue %buk_type_143 %reclaim_owner54, 0
  %reclaim_count56 = extractvalue %buk_type_143 %reclaim_owner54, 1
  %reclaim_cursor57 = extractvalue %buk_type_143 %reclaim_owner54, 6
  %reclaim_provider58 = extractvalue %buk_type_143 %reclaim_owner54, 3
  %reclaim_context59 = extractvalue %buk_type_143 %reclaim_owner54, 4
  %reclaim_has_backing62 = icmp ne ptr %reclaim_backing55, null
  br i1 %reclaim_has_backing62, label %reclaim_allocated60, label %reclaim_complete61

bb7:                                              ; preds = %list_reserve_resized_ok50, %list_reserve_no_growth17
  %invoke_success87 = load %buk_unit, ptr %invoke_success_5, align 1
  store i32 42, ptr %local_3, align 4
  %reclaim_owner88 = load %buk_type_143, ptr %local_2, align 8
  %reclaim_backing89 = extractvalue %buk_type_143 %reclaim_owner88, 0
  %reclaim_count90 = extractvalue %buk_type_143 %reclaim_owner88, 1
  %reclaim_cursor91 = extractvalue %buk_type_143 %reclaim_owner88, 6
  %reclaim_provider92 = extractvalue %buk_type_143 %reclaim_owner88, 3
  %reclaim_context93 = extractvalue %buk_type_143 %reclaim_owner88, 4
  %reclaim_has_backing96 = icmp ne ptr %reclaim_backing89, null
  br i1 %reclaim_has_backing96, label %reclaim_allocated94, label %reclaim_complete95

bb8:                                              ; preds = %list_reserve_failed16
  %reclaim_owner116 = load %buk_type_143, ptr %local_2, align 8
  %reclaim_backing117 = extractvalue %buk_type_143 %reclaim_owner116, 0
  %reclaim_count118 = extractvalue %buk_type_143 %reclaim_owner116, 1
  %reclaim_cursor119 = extractvalue %buk_type_143 %reclaim_owner116, 6
  %reclaim_provider120 = extractvalue %buk_type_143 %reclaim_owner116, 3
  %reclaim_context121 = extractvalue %buk_type_143 %reclaim_owner116, 4
  %reclaim_has_backing124 = icmp ne ptr %reclaim_backing117, null
  br i1 %reclaim_has_backing124, label %reclaim_allocated122, label %reclaim_complete123

box_allocate:                                     ; preds = %bb0
  %allocate_allocator_provider_present = icmp ne i64 %allocate_provider, 0
  %allocate_allocator_context_valid = icmp ne i64 %allocate_context, 0
  %allocate_allocator_valid = and i1 %allocate_allocator_provider_present, %allocate_allocator_context_valid
  br i1 %allocate_allocator_valid, label %allocate_allocator_authenticated, label %allocate_allocator_rejected

box_allocated:                                    ; preds = %allocate_allocator_operation_present
  %storage_backing_value = insertvalue %buk_type_143 undef, ptr %allocate_backing, 0
  %list_count_value = insertvalue %buk_type_143 %storage_backing_value, i64 0, 1
  %list_capacity_value = insertvalue %buk_type_143 %list_count_value, i64 1, 2
  %storage_provider_value = insertvalue %buk_type_143 %list_capacity_value, i64 %allocate_provider, 3
  %storage_context_value = insertvalue %buk_type_143 %storage_provider_value, i64 %allocate_context, 4
  %list_discharge_value = insertvalue %buk_type_143 %storage_context_value, i64 0, 5
  %list_cursor_value = insertvalue %buk_type_143 %list_discharge_value, i64 0, 6
  store %buk_type_143 %list_cursor_value, ptr %invoke_success_0, align 8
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
  %allocate_backing = call ptr %allocate_allocator_operation(i64 %allocate_context, i64 4, i64 4)
  %allocate_uses_scratch = icmp eq i64 %allocate_provider, ptrtoint (ptr @buk_scratch_allocator_provider to i64)
  %allocate_exhausted = icmp eq ptr %allocate_backing, null
  %scratch_capacity_exhausted = and i1 %allocate_uses_scratch, %allocate_exhausted
  store i1 %scratch_capacity_exhausted, ptr %scratch_panic_flag, align 1
  %box_allocation_succeeded = icmp ne ptr %allocate_backing, null
  br i1 %box_allocation_succeeded, label %box_allocated, label %box_allocation_failed

allocate_allocator_operation_missing:             ; preds = %allocate_allocator_abi_valid
  call void @buk.trap()
  unreachable

list_add_in_bounds:                               ; preds = %bb1
  %list_add_address = extractvalue %buk_type_143 %list_add_owner, 0
  %list_add_element = getelementptr i32, ptr %list_add_address, i64 %list_add_end
  store i32 42, ptr %list_add_element, align 4
  %list_add_next = add i64 %list_add_count, 1
  %list_add_count_address = getelementptr inbounds nuw %buk_type_143, ptr %local_2, i32 0, i32 1
  store i64 %list_add_next, ptr %list_add_count_address, align 8
  store %buk_unit zeroinitializer, ptr %checked_success_1, align 1
  br label %bb3

list_add_overflow:                                ; preds = %bb1
  %list_add_dispatch = extractvalue %buk_type_143 %list_add_owner, 5
  %list_add_trivial = icmp eq i64 %list_add_dispatch, 0
  br i1 %list_add_trivial, label %bb4, label %list_add_discharge

list_add_discharge:                               ; preds = %list_add_overflow
  %list_add_discharge_function = inttoptr i64 %list_add_dispatch to ptr
  %0 = call %buk_unit %list_add_discharge_function(i32 42)
  br label %bb4

typed_failure:                                    ; preds = %bb2
  %invoke_failure = load i32, ptr %invoke_failure_0, align 4
  %failure = insertvalue %buk_exit_279 { i8 1, i32 undef, i32 undef }, i32 %invoke_failure, 2
  ret %buk_exit_279 %failure

scratch_capacity_panic:                           ; preds = %bb2
  ret %buk_exit_279 { i8 2, i32 undef, i32 undef }

list_reserve_complete:                            ; preds = %bb3
  br i1 %list_reserve_enough, label %list_reserve_no_growth, label %list_reserve_grow

list_reserve_grow:                                ; preds = %list_reserve_complete
  %list_reserve_can_double = icmp ule i64 %list_reserve_capacity, 9223372036854775807
  %list_reserve_doubled = mul i64 %list_reserve_capacity, 2
  %list_reserve_growth = select i1 %list_reserve_can_double, i64 %list_reserve_doubled, i64 %list_reserve_required
  %list_reserve_use_growth = icmp ugt i64 %list_reserve_growth, %list_reserve_required
  %list_reserve_capacity3 = select i1 %list_reserve_use_growth, i64 %list_reserve_growth, i64 %list_reserve_required
  %list_reserve_bytes_overflow = icmp ugt i64 %list_reserve_capacity3, 4611686018427387903
  br i1 %list_reserve_bytes_overflow, label %list_reserve_failed, label %list_reserve_resize

list_reserve_failed:                              ; preds = %list_reserve_allocator_operation_present, %list_reserve_grow, %bb3
  store i32 1, ptr %invoke_failure_3, align 4
  br label %bb6

list_reserve_no_growth:                           ; preds = %list_reserve_complete
  store %buk_unit undef, ptr %invoke_success_3, align 1
  br label %bb5

list_reserve_resize:                              ; preds = %list_reserve_grow
  %list_reserve_provider = extractvalue %buk_type_143 %list_reserve_owner, 3
  %list_reserve_context = extractvalue %buk_type_143 %list_reserve_owner, 4
  %list_reserve_backing = extractvalue %buk_type_143 %list_reserve_owner, 0
  %list_existing_bytes = mul i64 %list_reserve_capacity, 4
  %list_reserve_bytes = mul i64 %list_reserve_capacity3, 4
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
  %list_reserve_resized = call ptr %list_reserve_allocator_operation(i64 %list_reserve_context, ptr %list_reserve_backing, i64 %list_existing_bytes, i64 %list_reserve_bytes, i64 4)
  %resize_uses_scratch = icmp eq i64 %list_reserve_provider, ptrtoint (ptr @buk_scratch_allocator_provider to i64)
  %resize_exhausted = icmp eq ptr %list_reserve_resized, null
  %scratch_capacity_exhausted4 = and i1 %resize_uses_scratch, %resize_exhausted
  store i1 %scratch_capacity_exhausted4, ptr %scratch_panic_flag, align 1
  %list_reserve_succeeded = icmp ne ptr %list_reserve_resized, null
  br i1 %list_reserve_succeeded, label %list_reserve_resized_ok, label %list_reserve_failed

list_reserve_allocator_operation_missing:         ; preds = %list_reserve_allocator_abi_valid
  call void @buk.trap()
  unreachable

list_reserve_resized_ok:                          ; preds = %list_reserve_allocator_operation_present
  %list_reserve_backing_address = getelementptr inbounds nuw %buk_type_143, ptr %local_2, i32 0, i32 0
  store ptr %list_reserve_resized, ptr %list_reserve_backing_address, align 8
  %list_reserve_capacity_address = getelementptr inbounds nuw %buk_type_143, ptr %local_2, i32 0, i32 2
  store i64 %list_reserve_capacity3, ptr %list_reserve_capacity_address, align 8
  store %buk_unit undef, ptr %invoke_success_3, align 1
  br label %bb5

reclaim_allocated:                                ; preds = %bb4
  %reclaim_allocator_provider_present = icmp ne i64 %reclaim_provider, 0
  %reclaim_allocator_context_valid = icmp ne i64 %reclaim_context, 0
  %reclaim_allocator_valid = and i1 %reclaim_allocator_provider_present, %reclaim_allocator_context_valid
  br i1 %reclaim_allocator_valid, label %reclaim_allocator_authenticated, label %reclaim_allocator_rejected

reclaim_complete:                                 ; preds = %reclaim_reclaim_complete, %bb4
  ret %buk_exit_279 { i8 2, i32 undef, i32 undef }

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

list_reserve_complete14:                          ; preds = %bb5
  br i1 %list_reserve_enough13, label %list_reserve_no_growth17, label %list_reserve_grow15

list_reserve_grow15:                              ; preds = %list_reserve_complete14
  %list_reserve_can_double18 = icmp ule i64 %list_reserve_capacity10, 9223372036854775807
  %list_reserve_doubled19 = mul i64 %list_reserve_capacity10, 2
  %list_reserve_growth20 = select i1 %list_reserve_can_double18, i64 %list_reserve_doubled19, i64 %list_reserve_required11
  %list_reserve_use_growth21 = icmp ugt i64 %list_reserve_growth20, %list_reserve_required11
  %list_reserve_capacity22 = select i1 %list_reserve_use_growth21, i64 %list_reserve_growth20, i64 %list_reserve_required11
  %list_reserve_bytes_overflow23 = icmp ugt i64 %list_reserve_capacity22, 4611686018427387903
  br i1 %list_reserve_bytes_overflow23, label %list_reserve_failed16, label %list_reserve_resize24

list_reserve_failed16:                            ; preds = %list_reserve_allocator_operation_present43, %list_reserve_grow15, %bb5
  store i32 1, ptr %invoke_failure_5, align 4
  br label %bb8

list_reserve_no_growth17:                         ; preds = %list_reserve_complete14
  store %buk_unit undef, ptr %invoke_success_5, align 1
  br label %bb7

list_reserve_resize24:                            ; preds = %list_reserve_grow15
  %list_reserve_provider25 = extractvalue %buk_type_143 %list_reserve_owner6, 3
  %list_reserve_context26 = extractvalue %buk_type_143 %list_reserve_owner6, 4
  %list_reserve_backing27 = extractvalue %buk_type_143 %list_reserve_owner6, 0
  %list_existing_bytes28 = mul i64 %list_reserve_capacity10, 4
  %list_reserve_bytes29 = mul i64 %list_reserve_capacity22, 4
  %list_reserve_allocator_provider_present32 = icmp ne i64 %list_reserve_provider25, 0
  %list_reserve_allocator_context_valid33 = icmp ne i64 %list_reserve_context26, 0
  %list_reserve_allocator_valid34 = and i1 %list_reserve_allocator_provider_present32, %list_reserve_allocator_context_valid33
  br i1 %list_reserve_allocator_valid34, label %list_reserve_allocator_authenticated30, label %list_reserve_allocator_rejected31

list_reserve_allocator_authenticated30:           ; preds = %list_reserve_resize24
  %list_reserve_allocator_provider35 = inttoptr i64 %list_reserve_provider25 to ptr
  %list_reserve_allocator_abi_address36 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %list_reserve_allocator_provider35, i32 0, i32 0
  %list_reserve_allocator_abi37 = load i64, ptr %list_reserve_allocator_abi_address36, align 8
  %list_reserve_allocator_abi_matches40 = icmp eq i64 %list_reserve_allocator_abi37, 1
  br i1 %list_reserve_allocator_abi_matches40, label %list_reserve_allocator_abi_valid38, label %list_reserve_allocator_abi_invalid39

list_reserve_allocator_rejected31:                ; preds = %list_reserve_resize24
  call void @buk.trap()
  unreachable

list_reserve_allocator_abi_valid38:               ; preds = %list_reserve_allocator_authenticated30
  %list_reserve_allocator_operation_address41 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %list_reserve_allocator_provider35, i32 0, i32 2
  %list_reserve_allocator_operation42 = load ptr, ptr %list_reserve_allocator_operation_address41, align 8
  %list_reserve_allocator_operation_valid45 = icmp ne ptr %list_reserve_allocator_operation42, null
  br i1 %list_reserve_allocator_operation_valid45, label %list_reserve_allocator_operation_present43, label %list_reserve_allocator_operation_missing44

list_reserve_allocator_abi_invalid39:             ; preds = %list_reserve_allocator_authenticated30
  call void @buk.trap()
  unreachable

list_reserve_allocator_operation_present43:       ; preds = %list_reserve_allocator_abi_valid38
  %list_reserve_resized46 = call ptr %list_reserve_allocator_operation42(i64 %list_reserve_context26, ptr %list_reserve_backing27, i64 %list_existing_bytes28, i64 %list_reserve_bytes29, i64 4)
  %resize_uses_scratch47 = icmp eq i64 %list_reserve_provider25, ptrtoint (ptr @buk_scratch_allocator_provider to i64)
  %resize_exhausted48 = icmp eq ptr %list_reserve_resized46, null
  %scratch_capacity_exhausted49 = and i1 %resize_uses_scratch47, %resize_exhausted48
  store i1 %scratch_capacity_exhausted49, ptr %scratch_panic_flag, align 1
  %list_reserve_succeeded51 = icmp ne ptr %list_reserve_resized46, null
  br i1 %list_reserve_succeeded51, label %list_reserve_resized_ok50, label %list_reserve_failed16

list_reserve_allocator_operation_missing44:       ; preds = %list_reserve_allocator_abi_valid38
  call void @buk.trap()
  unreachable

list_reserve_resized_ok50:                        ; preds = %list_reserve_allocator_operation_present43
  %list_reserve_backing_address52 = getelementptr inbounds nuw %buk_type_143, ptr %local_2, i32 0, i32 0
  store ptr %list_reserve_resized46, ptr %list_reserve_backing_address52, align 8
  %list_reserve_capacity_address53 = getelementptr inbounds nuw %buk_type_143, ptr %local_2, i32 0, i32 2
  store i64 %list_reserve_capacity22, ptr %list_reserve_capacity_address53, align 8
  store %buk_unit undef, ptr %invoke_success_5, align 1
  br label %bb7

reclaim_allocated60:                              ; preds = %bb6
  %reclaim_allocator_provider_present65 = icmp ne i64 %reclaim_provider58, 0
  %reclaim_allocator_context_valid66 = icmp ne i64 %reclaim_context59, 0
  %reclaim_allocator_valid67 = and i1 %reclaim_allocator_provider_present65, %reclaim_allocator_context_valid66
  br i1 %reclaim_allocator_valid67, label %reclaim_allocator_authenticated63, label %reclaim_allocator_rejected64

reclaim_complete61:                               ; preds = %reclaim_reclaim_complete80, %bb6
  %scratch_panicked84 = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked84, label %scratch_capacity_panic83, label %typed_failure82

reclaim_allocator_authenticated63:                ; preds = %reclaim_allocated60
  %reclaim_allocator_provider68 = inttoptr i64 %reclaim_provider58 to ptr
  %reclaim_allocator_abi_address69 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider68, i32 0, i32 0
  %reclaim_allocator_abi70 = load i64, ptr %reclaim_allocator_abi_address69, align 8
  %reclaim_allocator_abi_matches73 = icmp eq i64 %reclaim_allocator_abi70, 1
  br i1 %reclaim_allocator_abi_matches73, label %reclaim_allocator_abi_valid71, label %reclaim_allocator_abi_invalid72

reclaim_allocator_rejected64:                     ; preds = %reclaim_allocated60
  call void @buk.trap()
  unreachable

reclaim_allocator_abi_valid71:                    ; preds = %reclaim_allocator_authenticated63
  %reclaim_allocator_operation_address74 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider68, i32 0, i32 3
  %reclaim_allocator_operation75 = load ptr, ptr %reclaim_allocator_operation_address74, align 8
  %reclaim_allocator_operation_valid78 = icmp ne ptr %reclaim_allocator_operation75, null
  br i1 %reclaim_allocator_operation_valid78, label %reclaim_allocator_operation_present76, label %reclaim_allocator_operation_missing77

reclaim_allocator_abi_invalid72:                  ; preds = %reclaim_allocator_authenticated63
  call void @buk.trap()
  unreachable

reclaim_allocator_operation_present76:            ; preds = %reclaim_allocator_abi_valid71
  %reclaim_reclaimed79 = call i1 %reclaim_allocator_operation75(i64 %reclaim_context59, ptr %reclaim_backing55)
  br i1 %reclaim_reclaimed79, label %reclaim_reclaim_complete80, label %reclaim_reclaim_failed81

reclaim_allocator_operation_missing77:            ; preds = %reclaim_allocator_abi_valid71
  call void @buk.trap()
  unreachable

reclaim_reclaim_complete80:                       ; preds = %reclaim_allocator_operation_present76
  br label %reclaim_complete61

reclaim_reclaim_failed81:                         ; preds = %reclaim_allocator_operation_present76
  call void @buk.trap()
  unreachable

typed_failure82:                                  ; preds = %reclaim_complete61
  %invoke_failure85 = load i32, ptr %invoke_failure_3, align 4
  %failure86 = insertvalue %buk_exit_279 { i8 1, i32 undef, i32 undef }, i32 %invoke_failure85, 2
  ret %buk_exit_279 %failure86

scratch_capacity_panic83:                         ; preds = %reclaim_complete61
  ret %buk_exit_279 { i8 2, i32 undef, i32 undef }

reclaim_allocated94:                              ; preds = %bb7
  %reclaim_allocator_provider_present99 = icmp ne i64 %reclaim_provider92, 0
  %reclaim_allocator_context_valid100 = icmp ne i64 %reclaim_context93, 0
  %reclaim_allocator_valid101 = and i1 %reclaim_allocator_provider_present99, %reclaim_allocator_context_valid100
  br i1 %reclaim_allocator_valid101, label %reclaim_allocator_authenticated97, label %reclaim_allocator_rejected98

reclaim_complete95:                               ; preds = %reclaim_reclaim_complete114, %bb7
  %load_3 = load i32, ptr %local_3, align 4
  %success = insertvalue %buk_exit_279 { i8 0, i32 undef, i32 undef }, i32 %load_3, 1
  ret %buk_exit_279 %success

reclaim_allocator_authenticated97:                ; preds = %reclaim_allocated94
  %reclaim_allocator_provider102 = inttoptr i64 %reclaim_provider92 to ptr
  %reclaim_allocator_abi_address103 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider102, i32 0, i32 0
  %reclaim_allocator_abi104 = load i64, ptr %reclaim_allocator_abi_address103, align 8
  %reclaim_allocator_abi_matches107 = icmp eq i64 %reclaim_allocator_abi104, 1
  br i1 %reclaim_allocator_abi_matches107, label %reclaim_allocator_abi_valid105, label %reclaim_allocator_abi_invalid106

reclaim_allocator_rejected98:                     ; preds = %reclaim_allocated94
  call void @buk.trap()
  unreachable

reclaim_allocator_abi_valid105:                   ; preds = %reclaim_allocator_authenticated97
  %reclaim_allocator_operation_address108 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider102, i32 0, i32 3
  %reclaim_allocator_operation109 = load ptr, ptr %reclaim_allocator_operation_address108, align 8
  %reclaim_allocator_operation_valid112 = icmp ne ptr %reclaim_allocator_operation109, null
  br i1 %reclaim_allocator_operation_valid112, label %reclaim_allocator_operation_present110, label %reclaim_allocator_operation_missing111

reclaim_allocator_abi_invalid106:                 ; preds = %reclaim_allocator_authenticated97
  call void @buk.trap()
  unreachable

reclaim_allocator_operation_present110:           ; preds = %reclaim_allocator_abi_valid105
  %reclaim_reclaimed113 = call i1 %reclaim_allocator_operation109(i64 %reclaim_context93, ptr %reclaim_backing89)
  br i1 %reclaim_reclaimed113, label %reclaim_reclaim_complete114, label %reclaim_reclaim_failed115

reclaim_allocator_operation_missing111:           ; preds = %reclaim_allocator_abi_valid105
  call void @buk.trap()
  unreachable

reclaim_reclaim_complete114:                      ; preds = %reclaim_allocator_operation_present110
  br label %reclaim_complete95

reclaim_reclaim_failed115:                        ; preds = %reclaim_allocator_operation_present110
  call void @buk.trap()
  unreachable

reclaim_allocated122:                             ; preds = %bb8
  %reclaim_allocator_provider_present127 = icmp ne i64 %reclaim_provider120, 0
  %reclaim_allocator_context_valid128 = icmp ne i64 %reclaim_context121, 0
  %reclaim_allocator_valid129 = and i1 %reclaim_allocator_provider_present127, %reclaim_allocator_context_valid128
  br i1 %reclaim_allocator_valid129, label %reclaim_allocator_authenticated125, label %reclaim_allocator_rejected126

reclaim_complete123:                              ; preds = %reclaim_reclaim_complete142, %bb8
  %scratch_panicked146 = load i1, ptr %scratch_panic_flag, align 1
  br i1 %scratch_panicked146, label %scratch_capacity_panic145, label %typed_failure144

reclaim_allocator_authenticated125:               ; preds = %reclaim_allocated122
  %reclaim_allocator_provider130 = inttoptr i64 %reclaim_provider120 to ptr
  %reclaim_allocator_abi_address131 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider130, i32 0, i32 0
  %reclaim_allocator_abi132 = load i64, ptr %reclaim_allocator_abi_address131, align 8
  %reclaim_allocator_abi_matches135 = icmp eq i64 %reclaim_allocator_abi132, 1
  br i1 %reclaim_allocator_abi_matches135, label %reclaim_allocator_abi_valid133, label %reclaim_allocator_abi_invalid134

reclaim_allocator_rejected126:                    ; preds = %reclaim_allocated122
  call void @buk.trap()
  unreachable

reclaim_allocator_abi_valid133:                   ; preds = %reclaim_allocator_authenticated125
  %reclaim_allocator_operation_address136 = getelementptr inbounds nuw { i64, ptr, ptr, ptr }, ptr %reclaim_allocator_provider130, i32 0, i32 3
  %reclaim_allocator_operation137 = load ptr, ptr %reclaim_allocator_operation_address136, align 8
  %reclaim_allocator_operation_valid140 = icmp ne ptr %reclaim_allocator_operation137, null
  br i1 %reclaim_allocator_operation_valid140, label %reclaim_allocator_operation_present138, label %reclaim_allocator_operation_missing139

reclaim_allocator_abi_invalid134:                 ; preds = %reclaim_allocator_authenticated125
  call void @buk.trap()
  unreachable

reclaim_allocator_operation_present138:           ; preds = %reclaim_allocator_abi_valid133
  %reclaim_reclaimed141 = call i1 %reclaim_allocator_operation137(i64 %reclaim_context121, ptr %reclaim_backing117)
  br i1 %reclaim_reclaimed141, label %reclaim_reclaim_complete142, label %reclaim_reclaim_failed143

reclaim_allocator_operation_missing139:           ; preds = %reclaim_allocator_abi_valid133
  call void @buk.trap()
  unreachable

reclaim_reclaim_complete142:                      ; preds = %reclaim_allocator_operation_present138
  br label %reclaim_complete123

reclaim_reclaim_failed143:                        ; preds = %reclaim_allocator_operation_present138
  call void @buk.trap()
  unreachable

typed_failure144:                                 ; preds = %reclaim_complete123
  %invoke_failure147 = load i32, ptr %invoke_failure_5, align 4
  %failure148 = insertvalue %buk_exit_279 { i8 1, i32 undef, i32 undef }, i32 %invoke_failure147, 2
  ret %buk_exit_279 %failure148

scratch_capacity_panic145:                        ; preds = %reclaim_complete123
  ret %buk_exit_279 { i8 2, i32 undef, i32 undef }
}

define private %buk_exit_280 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d() {
bb0:
  %local_4 = alloca i32, align 4
  %local_1 = alloca i32, align 4
  %local_2 = alloca i32, align 4
  %local_3 = alloca i32, align 4
  %local_5 = alloca i32, align 4
  %invoke_success_0 = alloca i32, align 4
  %invoke_failure_0 = alloca i32, align 4
  %invoke_failure_panic = call %buk_exit_279 @__buk_9f86d081_c858ae617ad1e8cc670f0147cce612c5d361086b580a55596d93361180fa8204()
  %invoke_tag = extractvalue %buk_exit_279 %invoke_failure_panic, 0
  %invoke_success = extractvalue %buk_exit_279 %invoke_failure_panic, 1
  store i32 %invoke_success, ptr %invoke_success_0, align 4
  %invoke_failure = extractvalue %buk_exit_279 %invoke_failure_panic, 2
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
  %success = insertvalue %buk_exit_280 { i1 false, i32 undef }, i32 %load_5, 1
  ret %buk_exit_280 %success

bb3:                                              ; preds = %bb0
  %invoke_success1 = load i32, ptr %invoke_success_0, align 4
  store i32 %invoke_success1, ptr %local_4, align 4
  br label %bb2

bb4:                                              ; preds = %panic_dispatch_0
  %invoke_failure2 = load i32, ptr %invoke_failure_0, align 4
  store i32 %invoke_failure2, ptr %local_1, align 4
  br label %bb1

bb5:                                              ; preds = %panic_dispatch_0
  ret %buk_exit_280 { i1 true, i32 undef }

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
  %main = call %buk_exit_280 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d()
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
  %process_status_value = load i32, ptr %process_status, align 4
  call void @ExitProcess(i32 %process_status_value)
  unreachable

storage_leaked:                                   ; preds = %teardown
  call void @buk.trap()
  unreachable
}

attributes #0 = { nocallback nofree nosync nounwind speculatable willreturn memory(none) }
