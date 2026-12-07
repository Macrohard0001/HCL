#!/usr/bin/env bash
# v0.16.14 世界探索器：cubiomes 引擎一键构建（需 mingw-w64 或本机 gcc）。
# 用法：bash native/build.sh          # 构建全部（Windows dll + Linux so）
# 产出：native/bin/Cubiomes.dll（win-x64 运行时用）+ native/bin/libCubiomes.so（Linux 测试用）
set -e
cd "$(dirname "$0")"
if [ ! -f cubiomes/generator.h ]; then
  echo "拉取 cubiomes（MIT，Cubitect/cubiomes @ e61f905）…"
  git clone --depth 1 https://github.com/Cubitect/cubiomes.git cubiomes
fi
mkdir -p bin
SRC="biomenoise.c biomes.c finders.c generator.c layers.c noise.c quadbase.c util.c hm_glue.c"
if command -v x86_64-w64-mingw32-gcc >/dev/null; then
  (cd cubiomes && cp ../hm_glue.c . && x86_64-w64-mingw32-gcc -shared -O2 -o ../bin/Cubiomes.dll $SRC -lm)
  echo "OK: bin/Cubiomes.dll"
else
  echo "未找到 x86_64-w64-mingw32-gcc（apt install gcc-mingw-w64-x86-64-win32）——跳过 Windows dll"
fi
if command -v gcc >/dev/null; then
  (cd cubiomes && cp ../hm_glue.c . && gcc -shared -fPIC -O2 -o ../bin/libCubiomes.so $SRC -lm)
  echo "OK: bin/libCubiomes.so（Linux 测试用）"
fi
echo "完成。发行版 zip 内已附带预编译 Cubiomes.dll，普通用户无需自行构建。"
