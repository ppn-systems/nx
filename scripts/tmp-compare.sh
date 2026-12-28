# TEMPORARY: the same sign-in and restart on an APK with neither trimming nor AOT, to tell which fault trimming brings.
set -euo pipefail
mkdir -p "$PLAIN"
rm -rf artifacts
dotnet publish app/Nx.Android/Nx.Android.csproj -c Release -r android-x64 -o "$RUNNER_TEMP/apk-plain" \
  -p:AndroidPackageFormat=apk -p:PublishTrimmed=false -p:RunAOTCompilation=false
adb="$ANDROID_HOME/platform-tools/adb"
"$adb" uninstall com.ppnsys.nx
"$adb" install -g "$RUNNER_TEMP/apk-plain/com.ppnsys.nx-Signed.apk"
OUT="$PLAIN" QUICK=1 python3 -I scripts/tmp-signin.py
"$adb" logcat -d > "$PLAIN/logcat.txt"
