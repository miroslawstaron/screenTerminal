#!/bin/sh
# Use the system shell. Stop if a command fails or a variable is missing.
set -eu
#
source_dir=$(CDPATH='' cd -- "$(dirname -- "$0")" && pwd)  # Find this script's directory from any working directory.
output_dir="$source_dir/../bin/macos"  # Put generated files under the repository's bin directory.
bundle_name="M's terminal.saver"  # Use the suffix that macOS recognizes for screen savers.
mkdir -p "$output_dir"  # Create the output directory if needed.
output_dir=$(CDPATH='' cd -- "$output_dir" && pwd)  # Normalize the path before printing it.
stage=$(mktemp -d "$output_dir/.build.XXXXXXXX")  # Assemble the bundle in its own temporary directory.
trap 'rm -rf -- "$stage"' EXIT  # Clean up the temporary directory after the build.
#
bundle="$stage/$bundle_name"  # Identify the new screen saver bundle in staging.
contents="$bundle/Contents"  # macOS looks for bundle metadata in Contents.
resources="$contents/Resources"  # Keep images and readable source alongside the executable.
mkdir -p "$contents/MacOS" "$resources"  # Create the standard executable and resource directories.
#
# Ask Xcode's compiler for both Mac architectures and set the oldest supported system version.
# Enable Objective-C memory management, compiler warnings, and optimization, then link the UI and saver APIs.
# Link QuartzCore for timing and Core Text for the digital rain glyphs.
# Compile the two implementations into one loadable screen saver executable.
xcrun --sdk macosx clang -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 \
    -fobjc-arc -Wall -Wextra -O2 -bundle -framework AppKit -framework ScreenSaver \
    -framework QuartzCore -framework CoreText \
    "$source_dir/TerminalSaverView.m" "$source_dir/MatrixRain.m" -o "$contents/MacOS/MsTerminal"
cp "$source_dir/Info.plist" "$contents/"  # Add the metadata the macOS host reads to load the saver.
# Include the source displayed by the terminal animation and the four logos used in the end-message rotation.
cp "$source_dir/TerminalSaverView.m" \
    "$source_dir/../assets/ai-engineering-lab.png" "$source_dir/../assets/agentic-ai.png" \
    "$source_dir/../assets/paperzone.png" "$source_dir/../assets/metriczone.png" "$resources/"
# Install the same MetricZone image as the picker artwork in PNG and legacy TIFF formats.
cp "$resources/metriczone.png" "$resources/thumbnail.png"  # Use the exact MetricZone logo as the static PNG thumbnail.
# Write a lossless compressed TIFF for older Screen Saver pickers.
sips -s format tiff -s formatOptions lzw "$resources/thumbnail.png" \
    --out "$resources/thumbnail.tiff" >/dev/null
codesign --force --sign - "$bundle"  # Create a local ad hoc signature covering the executable and resources.
ditto "$bundle" "$output_dir/$bundle_name"  # Publish the completed bundle after signing succeeds.
printf '%s\n' "$output_dir/$bundle_name"  # Print the path to the installable screen saver.
