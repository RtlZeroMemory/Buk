; ModuleID = 'Main'
source_filename = "Main"
target datalayout = "e-m:w-p270:32:32-p271:32:32-p272:64:64-i64:64-i128:128-f80:128-n8:16:32:64-S128"
target triple = "x86_64-pc-windows-msvc"

%buk_async_frame_header = type { i8, i32, ptr, ptr, ptr, i32, i32, i32, ptr, ptr, ptr, i32, i8, i8 }
%buk_async_scheduler = type { ptr, i64, i64, ptr, i64, i64, i64, i64, i8, i8, i8, i64 }

@__buk_runtime_instrumentation_none = constant i8 1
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
  ret ptr null
}

define private ptr @buk_system_allocator_resize(i64 %0, ptr %1, i64 %2, i64 %3, i64 %4) {
entry:
  ret ptr null
}

define private i1 @buk_system_allocator_reclaim(i64 %0, ptr %1) {
entry:
  ret i1 false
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

define private i32 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d() {
bb0:
  %local_1 = alloca i32, align 4
  store i32 42, ptr %local_1, align 4
  %load_1 = load i32, ptr %local_1, align 4
  ret i32 %load_1
}

define i32 @mainCRTStartup() {
entry:
  %argument_count_out = alloca i32, align 4
  %command_line = call ptr @GetCommandLineW()
  %argument_values = call ptr @CommandLineToArgvW(ptr %command_line, ptr %argument_count_out)
  %arguments_available = icmp ne ptr %argument_values, null
  br i1 %arguments_available, label %arguments_acquired, label %arguments_unavailable

arguments_acquired:                               ; preds = %entry
  %argument_count = load i32, ptr %argument_count_out, align 4
  %argument_count_nonnegative = icmp sge i32 %argument_count, 0
  %arguments_empty = icmp eq i32 %argument_count, 0
  %argument_vector_available = icmp ne ptr %argument_values, null
  %argument_vector_valid = or i1 %arguments_empty, %argument_vector_available
  %arguments_input_valid = and i1 %argument_count_nonnegative, %argument_vector_valid
  br i1 %arguments_input_valid, label %arguments_valid, label %arguments_invalid

arguments_unavailable:                            ; preds = %entry
  call void @ExitProcess(i32 102)
  unreachable

arguments_valid:                                  ; preds = %arguments_acquired
  %argument_count_size = zext i32 %argument_count to i64
  store i64 %argument_count_size, ptr @__buk_process_argument_count, align 8
  store ptr %argument_values, ptr @__buk_process_argument_values, align 8
  %main = call i32 @__buk_9f86d081_a5172c3cdf79b37773fa414fce977b740879358c35444cb1cb486c87c692134d()
  %process_status = alloca i32, align 4
  store i32 %main, ptr %process_status, align 4
  br label %teardown

arguments_invalid:                                ; preds = %arguments_acquired
  %0 = call ptr @LocalFree(ptr %argument_values)
  call void @ExitProcess(i32 102)
  unreachable

teardown:                                         ; preds = %arguments_valid
  %1 = call ptr @LocalFree(ptr %argument_values)
  %process_status_value = load i32, ptr %process_status, align 4
  call void @ExitProcess(i32 %process_status_value)
  unreachable
}
