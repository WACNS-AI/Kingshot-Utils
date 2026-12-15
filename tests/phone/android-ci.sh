#!/usr/bin/env bash
# CI entry point inside the Android emulator (ReactiveCircus/android-emulator-runner): readies the emulator and Chrome, then
# runs the given flows with run.sh. Usage: android-ci.sh FLOW...
set -uo pipefail
# The emulator can report boot completed while its system services are still starting; wait for the package manager.
for _ in $(seq 60); do adb shell pm path android > /dev/null 2>&1 && break; sleep 5; done
# A slow CI emulator can raise "Pixel Launcher isn't responding"; hide those dialogs and close any already open.
adb shell settings put global hide_error_dialogs 1 > /dev/null 2>&1 || true
adb shell am broadcast -a android.intent.action.CLOSE_SYSTEM_DIALOGS > /dev/null 2>&1 || true
# Chrome reads extra command-line flags from this file when it is the debug app: skip its first-run screens and the
# offer to translate the Arabic pages (which would cover the page with a bar of its own).
adb shell 'echo "_ --disable-fre --no-default-browser-check --no-first-run --disable-translate --disable-features=Translate,TranslateUI" > /data/local/tmp/chrome-command-line'
adb shell am set-debug-app --persistent com.android.chrome > /dev/null 2>&1 || true
adb shell am force-stop com.android.chrome > /dev/null 2>&1 || true
# The site's sign-in cookies are Secure. Over plain http a browser keeps a Secure cookie only from localhost, so the emulator
# reaches the runner's site as localhost through adb's port forward (the iOS simulator shares the runner's localhost), not
# as 10.0.2.2, where Chrome would drop the cookie and every signed-in check would find itself signed out.
adb reverse "tcp:$PHONE_CHECKS_PORT" "tcp:$PHONE_CHECKS_PORT"
echo "Chrome $(adb shell dumpsys package com.android.chrome | sed -n 's/^ *versionName=//p' | head -n 1)"
bash tests/phone/run.sh android device-results/android "$@"
