// 分享链接：代码压缩后放在网址的 # 部分，不经过服务器。格式为 #v1=<deflate 压缩后的 base64url>。

const prefix = "#v1=";
const maximumBytes = 100 * 1024;
const tooLarge = "分享的代码超过 100 KB 上限";

async function pipe(bytes, transform, limit = Infinity) {
  const chunks = [];
  let total = 0;
  for await (const chunk of iterate(new Blob([bytes]).stream().pipeThrough(transform))) {
    total += chunk.length;
    // 边解压边检查，很小的恶意链接也可能展开成极大的内容。
    if (total > limit) throw new Error(tooLarge);
    chunks.push(chunk);
  }
  return new Uint8Array(await new Blob(chunks).arrayBuffer());
}

// Safari 的 ReadableStream 尚不支持异步迭代。
async function* iterate(stream) {
  const reader = stream.getReader();
  try {
    for (let step = await reader.read(); !step.done; step = await reader.read()) yield step.value;
  } finally {
    reader.cancel().catch(() => {});
  }
}

/** 代码过大时抛出可直接显示的错误：生成出来的链接也无法打开。 */
export async function encodeShare(source) {
  const sourceBytes = new TextEncoder().encode(source);
  if (sourceBytes.length > maximumBytes) throw new Error(tooLarge);
  const bytes = await pipe(sourceBytes, new CompressionStream("deflate-raw"));
  let binary = "";
  for (const byte of bytes) binary += String.fromCharCode(byte);
  return prefix + btoa(binary).replaceAll("+", "-").replaceAll("/", "_").replaceAll("=", "");
}

/** 不是分享链接时返回 null；链接损坏或内容过大时抛出可直接显示的错误。 */
export async function decodeShare(hash) {
  if (!hash.startsWith("#v")) return null;
  if (!hash.startsWith(prefix)) throw new Error("不支持的分享链接版本");
  let bytes;
  try {
    const binary = atob(hash.slice(prefix.length).replaceAll("-", "+").replaceAll("_", "/"));
    bytes = Uint8Array.from(binary, (character) => character.charCodeAt(0));
    bytes = await pipe(bytes, new DecompressionStream("deflate-raw"), maximumBytes);
    return new TextDecoder("utf-8", { fatal: true }).decode(bytes);
  } catch (error) {
    if (error.message === tooLarge) throw error;
    throw new Error("分享链接不完整或已损坏");
  }
}
