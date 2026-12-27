#!/bin/sh
# Descarrega as vozes Kokoro (Apache 2.0) e confirma que são exatamente as que foram testadas.
set -eu
folder="${1:-models}"
base="https://github.com/thewh1teagle/kokoro-onnx/releases/download/model-files-v1.0"
mkdir -p "$folder"
cd "$folder"
for file in kokoro-v1.0.onnx voices-v1.0.bin; do
  [ -f "$file" ] || { curl -fL --retry 3 -o "$file.tmp" "$base/$file" && mv "$file.tmp" "$file"; }
done
sha256sum -c - <<'SOMAS'
7d5df8ecf7d4b1878015a32686053fd0eebe2bc377234608764cc0ef3636a6c5  kokoro-v1.0.onnx
bca610b8308e8d99f32e6fe4197e7ec01679264efed0cac9140fe9c29f1fbf7d  voices-v1.0.bin
SOMAS
