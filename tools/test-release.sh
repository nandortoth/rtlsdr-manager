#!/usr/bin/env bash
#
# RTL-SDR Manager Library for .NET
# Copyright (C) 2018-2026 Nandor Toth <dev@nandortoth.com>
#
# This program is free software: you can redistribute it and/or modify
# it under the terms of the GNU General Public License as published by
# the Free Software Foundation, either version 3 of the License, or
# (at your option) any later version.
#
# This program is distributed in the hope that it will be useful,
# but WITHOUT ANY WARRANTY; without even the implied warranty of
# MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
# GNU General Public License for more details.
#
# You should have received a copy of the GNU General Public License
# along with this program.  If not, see http://www.gnu.org/licenses.
#
# The release gate: everything that must hold before a version is tagged.
#
# This exists because the alternative is remembering several commands, in order, with the
# flags that matter: --no-incremental, because a repeated build does not re-report warnings
# and prints zero whether or not any exist, and the device health checks around the harness,
# because a worn dongle fails it in a way that looks like a code regression.
#
# What it verifies is that *this library* is releasable. A crash originating in librtlsdr is
# not a release blocker here: it is a documented limitation with a fix already submitted, and
# it fires at random, so testing against a stock native library would make the gate pass or
# fail by luck. The hardware step therefore runs against a known-good native layer, which the
# gate builds for itself from patches/ rather than asking the operator to remember to.
#
# The limitation of that is worth stating: this checks the library against a corrected
# librtlsdr, not against the one users currently have. That is the right question for a
# wrapper, and it is not end-to-end validation of what a user will experience.
#
# Needs a dongle and network. Use --skip-hardware or --skip-patches to run a subset, at the
# cost of the gate no longer being a release gate.

set -euo pipefail
source "$(dirname "${BASH_SOURCE[0]}")/hw-common.sh"

SKIP_HARDWARE=0
SKIP_PATCHES=0
LIBRARY=""

while [[ $# -gt 0 ]]; do
    case "$1" in
        --skip-hardware) SKIP_HARDWARE=1; shift ;;
        --skip-patches)  SKIP_PATCHES=1; shift ;;
        --library)       LIBRARY="${2:-}"; shift 2 ;;
        --help)
            echo "test-release.sh [--skip-hardware] [--skip-patches] [--library PATH]"
            echo
            echo "Runs everything that must pass before tagging a release:"
            echo "  1. The version agrees everywhere it is written"
            echo "  2. Only the native adapters call the native library"
            echo "  3. Debug build, no warnings   (--no-incremental, so warnings are re-reported)"
            echo "  4. Release build, no warnings"
            echo "  5. Unit tests, with a line coverage report (a report, never a threshold)"
            echo "  6. Vendored patches still apply and compile   (needs network)"
            echo "  7. Hardware harness between health checks     (needs a dongle)"
            echo
            echo "Step 7 runs against a native library the gate builds itself from patches/,"
            echo "so a librtlsdr defect cannot fail a release of this library. That means it"
            echo "verifies this library against a corrected native layer, not against the one"
            echo "users currently have."
            echo
            echo "Exit codes: 0 everything passed, 1 something failed, 3 a step was skipped"
            echo "so the run is not a release gate. Only 0 means releasable, which is what"
            echo "makes 'test-release.sh && git tag ...' safe to write."
            echo
            echo "--library overrides the built library, for checking against something else."
            exit 0
            ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

RAN=()
FAILED=""

WORKDIR="$(mktemp -d)"
trap 'rm -rf "$WORKDIR"' EXIT

fail() {
    FAILED="$1"
    echo
    echo "  FAIL  $1"
    echo
    echo "Steps that ran: ${RAN[*]:-none}"
    echo "This is not a releasable state."
    exit 1
}

# Builds and refuses to continue if the compiler reported anything at all.
# --no-incremental is the point: without it a build that has nothing to do prints
# "0 Warning(s)" regardless of whether warnings exist.
build_clean() {
    local config="$1"
    local log
    log="$(mktemp)"

    if ! dotnet build -c "$config" --no-incremental --nologo > "$log" 2>&1; then
        sed 's/^/        /' "$log" | tail -20
        fail "the $config build did not succeed"
    fi

    local warnings
    warnings="$(grep -oE '[0-9]+ Warning\(s\)' "$log" | head -1 | grep -oE '^[0-9]+' || echo 0)"

    if [[ "$warnings" != "0" ]]; then
        grep -E "warning " "$log" | sed 's/^/        /' | head -15
        fail "the $config build produced $warnings warning(s); zero is the standard"
    fi

    echo "  PASS  $config builds with no warnings"
    RAN+=("$config-build")
}

# Prints line coverage per library file, least covered first, from a Cobertura report.
# Informational only: a number to look at, never a reason to fail. Generated interop code is
# left out, because its coverage says nothing about this library's own logic.
report_coverage() {
    local report
    # Guarded: under pipefail a find that fails, because the collector wrote nothing, would
    # otherwise end the whole gate here, silently, straight after the tests passed.
    report="$(find "$WORKDIR/coverage" -name '*.cobertura.xml' 2> /dev/null | head -1 || true)"

    if [[ -z "$report" ]]; then
        echo "  NOTE  no coverage report was produced"
        return
    fi

    if ! command -v python3 > /dev/null 2>&1; then
        echo "  NOTE  python3 is not installed, so the coverage report is not summarized"
        return
    fi

    python3 -I - "$report" <<'PYTHON' || echo "  NOTE  the coverage report could not be summarized"
import collections
import sys
import xml.etree.ElementTree as ElementTree

files = collections.defaultdict(lambda: [0, 0])
for package in ElementTree.parse(sys.argv[1]).getroot().iter("package"):
    if package.get("name") != "RtlSdrManager":
        continue
    for cls in package.iter("class"):
        name = cls.get("filename").replace("\\", "/").split("src/RtlSdrManager/")[-1]
        if "/obj/" in "/" + name:
            continue
        for line in cls.findall("lines/line"):
            files[name][1] += 1
            files[name][0] += int(line.get("hits")) > 0

covered = sum(hit for hit, _ in files.values())
total = sum(count for _, count in files.values())
print(f"  INFO  line coverage {100 * covered / max(total, 1):.1f}% ({covered} of {total} lines)")
for name, (hit, count) in sorted(files.items(), key=lambda item: item[1][0] / max(item[1][1], 1)):
    print(f"        {100 * hit / max(count, 1):5.1f}%  {name}")
PYTHON
}

hw_heading "1. Version consistency"
if "$HW_ROOT/tools/test-version.sh" > "$WORKDIR/version.log" 2>&1; then
    echo "  PASS  the version agrees everywhere"
    RAN+=(version)
else
    sed 's/^/        /' "$WORKDIR/version.log"
    fail "the version does not agree everywhere it is written"
fi

hw_heading "2. Native call boundary"
# Only the adapters may call into the native library. Everything else goes through the
# IRtlSdrLibrary and IRtlSdrDevice seam, which is what lets the unit tests' fake device stand
# in for it; a direct call would bypass the fake, and because librtlsdr is installed on the
# machines that run this, the tests would still pass here and fail wherever it is not.
# Naming the callback's delegate type is fine: only calls are matched.
boundary="$(grep -rnE 'LibRtlSdr\.(rtlsdr_|OpenDevice)' "$HW_ROOT/src" --include='*.cs' \
    | grep -v '/obj/' \
    | grep -vE '/Interop/(LibRtlSdr|NativeRtlSdrDevice|NativeRtlSdrLibrary|SafeRtlSdrHandle)\.cs:' \
    || true)"
if [[ -z "$boundary" ]]; then
    echo "  PASS  only the native adapters call the native library"
    RAN+=(boundary)
else
    sed "s|^$HW_ROOT/|        |" <<< "$boundary"
    fail "native calls outside the adapters; route them through IRtlSdrDevice or IRtlSdrLibrary"
fi

hw_heading "3. Debug build"
build_clean Debug

hw_heading "4. Release build"
build_clean Release

hw_heading "5. Unit tests"
if dotnet test -v q --nologo --collect "Code Coverage;Format=cobertura" \
        --results-directory "$WORKDIR/coverage" > "$WORKDIR/tests.log" 2>&1; then
    echo "  PASS  $(grep -oE 'Passed:[[:space:]]*[0-9]+' "$WORKDIR/tests.log" | head -1) "
    RAN+=(tests)
    report_coverage
else
    tail -20 "$WORKDIR/tests.log" | sed 's/^/        /'
    fail "the unit tests did not pass"
fi

hw_heading "6. Vendored patches"
if [[ $SKIP_PATCHES -eq 1 ]]; then
    echo "  SKIP  --skip-patches was passed"
else
    if "$HW_ROOT/tools/test-patches.sh" > "$WORKDIR/patches.log" 2>&1; then
        echo "  PASS  every patch still applies and compiles"
        RAN+=(patches)
    else
        sed 's/^/        /' "$WORKDIR/patches.log" | tail -15
        fail "a vendored patch no longer applies"
    fi
fi

hw_heading "7. Hardware verification"
if [[ $SKIP_HARDWARE -eq 1 ]]; then
    echo "  SKIP  --skip-hardware was passed"
else
    # The gate provisions its own native layer rather than asking the operator to remember
    # one. Anything else means a librtlsdr defect can fail a release of this library, at
    # random.
    if [[ -z "$LIBRARY" ]]; then
        echo "  ....  building a corrected librtlsdr to verify against"

        if "$HW_ROOT/tools/build-native.sh" --output "$WORKDIR/native.dylib" \
                --patch "$HW_ROOT/patches/librtlsdr-async-cancel-fix.diff" \
                > "$WORKDIR/native.log" 2>&1; then
            LIBRARY="$WORKDIR/native.dylib"
            echo "  PASS  built a corrected native library for this run"
        else
            sed 's/^/        /' "$WORKDIR/native.log" | tail -15
            fail "could not build a native library to verify against"
        fi
    else
        echo "  NOTE  using the library given with --library: $LIBRARY"
    fi

    verify_args=(--library "$LIBRARY")

    if "$HW_ROOT/tools/test-verify.sh" "${verify_args[@]}" \
            > "$WORKDIR/verify.log" 2>&1; then
        echo "  PASS  $(grep -oE 'passed=[0-9]+ failed=[0-9]+ skipped=[0-9]+' "$WORKDIR/verify.log" | head -1)"
        RAN+=(hardware)
    else
        sed 's/^/        /' "$WORKDIR/verify.log" | tail -20

        # A signal rather than a check failure means the process was killed, which on a stock
        # librtlsdr is the known use-after-free rather than anything about this release. A
        # library that will not load is reported with its own code and message instead, so it
        # cannot be mistaken for this.
        if grep -qE "harness exited (139|134)" "$WORKDIR/verify.log"; then
            echo
            echo "        The harness was killed by a signal, not failed by a check. That is"
            echo "        the native use-after-free, reached by the close-and-reopen the"
            echo "        harness performs, and it means the library in use is not patched."
            echo "        Drop --library and the gate will build a corrected one itself."
        fi

        fail "the hardware harness did not pass"
    fi
fi

hw_heading "Result"

if [[ $SKIP_HARDWARE -eq 1 || $SKIP_PATCHES -eq 1 ]]; then
    echo "  INCOMPLETE  everything that ran passed, but a step was skipped."
    echo "              Steps that ran: ${RAN[*]}"
    echo "              Run without --skip-* before tagging."

    # Exits nonzero on purpose. Everything that ran passed, but the run is not a release
    # gate, and "tools/test-release.sh --skip-hardware && git tag" must not tag a build
    # whose hardware was never verified. A distinct code lets a caller tell an incomplete
    # run from a failing one.
    exit 3
fi

echo "  PASS  version, build, tests, patches and hardware all clean"

# test-version.sh reports an undated section as a note rather than a failure, because the
# date is set at tag time. Repeat it here only while it is still true: a reminder that fires
# after it has been acted on teaches people to skim past this line.
if grep -q "still UNRELEASED" "$WORKDIR/version.log"; then
    echo "        Remaining before tagging: set the CHANGELOG date and its summary row."
else
    echo "        The CHANGELOG is dated; this is ready to tag."
fi
exit 0
