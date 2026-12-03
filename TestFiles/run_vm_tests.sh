#!/bin/bash
set -o pipefail
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "${SCRIPT_DIR}/_test_runner_common.sh"
cd "${SCRIPT_DIR}" || exit 1
run_old8_suite "Virtual Machine" "-vm" "./VirtualMachine" "$@"
