#!/bin/bash
# 公共 .old8 测试运行器，供 run_syntax_tests.sh / run_interpreter_tests.sh /
# run_compiler_tests.sh / run_vm_tests.sh 共用。

run_old8_suite() {
    local suite_name="$1"
    local mode_flag="$2"
    local search_dir="$3"
    shift 3

    local filter=""
    local timeout_sec=15
    local skip_build=0
    local verbose=0

    while [ $# -gt 0 ]; do
        case "$1" in
            --filter|-f)
                filter="$2"
                shift 2
                ;;
            --timeout|-t)
                timeout_sec="$2"
                shift 2
                ;;
            --no-build)
                skip_build=1
                shift
                ;;
            --verbose|-v)
                verbose=1
                shift
                ;;
            --help|-h)
                echo "Usage: $0 [pattern] [--filter <pattern>] [--timeout <sec>] [--no-build] [--verbose]"
                echo "  pattern / --filter  仅运行路径包含该子串的 .old8 测试文件（不区分大小写）"
                echo "  --timeout <sec>     单文件超时时间，默认 15 秒"
                echo "  --no-build          跳过前置 dotnet build"
                echo "  --verbose           打印每个通过用例的详细输出"
                return 0
                ;;
            -*)
                echo "未知参数: $1 (使用 --help 查看用法)" >&2
                return 2
                ;;
            *)
                filter="$1"
                shift
                ;;
        esac
    done

    echo "Running ${suite_name} tests (mode: ${mode_flag})..."

    if [ "$skip_build" -eq 0 ]; then
        dotnet build ../Old8Lang.App --nologo -v q || return 1
    fi

    local app_dll="../Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll"
    local use_dll=0
    if [ -f "$app_dll" ]; then
        use_dll=1
    fi

    local success=0
    local failed=0
    local assert_failed=0
    local runtime_failed=0
    local timeout_failed=0
    local crash_failed=0
    local unexpected_pass=0
    local failed_entries=()

    local test_files=()
    while IFS= read -r file; do
        if [ -n "$filter" ]; then
            if ! echo "$file" | grep -iq "$filter"; then
                continue
            fi
        fi
        test_files+=("$file")
    done < <(find "$search_dir" -type f -name "*.old8" | sort)

    if [ ${#test_files[@]} -eq 0 ]; then
        echo "⚠️  未匹配到任何 .old8 测试文件 (dir=$search_dir, filter=$filter)"
        return 1
    fi

    local tmp_out
    tmp_out=$(mktemp)
    trap 'rm -f "$tmp_out"' RETURN

    for file in "${test_files[@]}"; do
        # 末行 error 标记约定（大小写不敏感）
        local has_error_marker
        has_error_marker=$(tail -n 1 "$file" | grep -i "error")

        : > "$tmp_out"
        if [ "$use_dll" -eq 1 ]; then
            dotnet "$app_dll" "$mode_flag" "$file" >"$tmp_out" 2>&1 &
        else
            dotnet run --no-build --project ../Old8Lang.App -- "$mode_flag" "$file" >"$tmp_out" 2>&1 &
        fi
        local pid=$!

        local elapsed=0
        while [ "$elapsed" -lt "$timeout_sec" ]; do
            if kill -0 "$pid" 2>/dev/null; then
                sleep 1
                elapsed=$((elapsed + 1))
            else
                break
            fi
        done

        local exit_code=0
        if kill -0 "$pid" 2>/dev/null; then
            kill -9 "$pid" 2>/dev/null
            wait "$pid" 2>/dev/null
            exit_code=124
        else
            wait "$pid" 2>/dev/null
            exit_code=$?
        fi

        if [ -n "$has_error_marker" ]; then
            if [ "$exit_code" -eq 124 ]; then
                echo "❌ FAIL [TIMEOUT] $file (expected error but timed out after ${timeout_sec}s)"
                failed=$((failed + 1))
                timeout_failed=$((timeout_failed + 1))
                failed_entries+=("[TIMEOUT] $file")
            elif [ "$exit_code" -ge 128 ]; then
                echo "❌ FAIL [CRASH] $file (exit=$exit_code)"
                failed=$((failed + 1))
                crash_failed=$((crash_failed + 1))
                failed_entries+=("[CRASH] $file")
            elif [ "$exit_code" -ne 0 ]; then
                echo "✅ PASS (expected failure) $file"
                success=$((success + 1))
            else
                echo "❌ FAIL [UNEXPECTED_PASS] $file (expected failure but exited 0)"
                failed=$((failed + 1))
                unexpected_pass=$((unexpected_pass + 1))
                failed_entries+=("[UNEXPECTED_PASS] $file")
            fi
        else
            if [ "$exit_code" -eq 0 ]; then
                echo "✅ PASS $file"
                if [ "$verbose" -eq 1 ]; then
                    sed 's/^/    /' "$tmp_out"
                fi
                success=$((success + 1))
            else
                local category="RUNTIME_OR_COMPILE_ERROR"
                if [ "$exit_code" -eq 124 ]; then
                    category="TIMEOUT"
                    timeout_failed=$((timeout_failed + 1))
                elif [ "$exit_code" -ge 128 ] || grep -qE "Segmentation fault|InvalidProgramException|StackOverflowException|Fatal error" "$tmp_out"; then
                    category="CRASH"
                    crash_failed=$((crash_failed + 1))
                elif grep -qE "ASSERTION_ERROR|AssertionError" "$tmp_out"; then
                    category="ASSERTION_FAIL"
                    assert_failed=$((assert_failed + 1))
                else
                    runtime_failed=$((runtime_failed + 1))
                fi

                echo "❌ FAIL [${category}] $file (exit=$exit_code)"
                head -n 12 "$tmp_out" | sed 's/^/    /'
                failed=$((failed + 1))
                failed_entries+=("[${category}] $file")
            fi
        fi
    done

    echo ""
    echo "------------------------------"
    echo "=== ${suite_name} Test Results ==="
    echo "Total:  $((success + failed))"
    echo "Passed: $success"
    echo "Failed: $failed"
    if [ "$failed" -gt 0 ]; then
        echo "  - ASSERTION_FAIL:           $assert_failed"
        echo "  - RUNTIME_OR_COMPILE_ERROR: $runtime_failed"
        echo "  - TIMEOUT:                  $timeout_failed"
        echo "  - CRASH:                    $crash_failed"
        echo "  - UNEXPECTED_PASS:          $unexpected_pass"
        echo "❌ Failed files:"
        for entry in "${failed_entries[@]}"; do
            echo "  - $entry"
        done
        echo "❌ Some ${suite_name} tests failed!"
        return 1
    else
        echo "🎉 All ${suite_name} tests passed!"
        return 0
    fi
}
