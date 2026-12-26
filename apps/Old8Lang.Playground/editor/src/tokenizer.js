// Old8Lang 的高亮分词器。只负责着色，不做语法判断；关键字由语言运行时提供。

const typeNames = new Set(["int", "double", "string", "bool", "char", "void", "any", "object"]);
const constants = new Map([["true", "bool"], ["false", "bool"], ["null", "null"]]);

/** @param {{ reserved: string[], contextual: string[] }} keywords */
export function tokenizer({ reserved, contextual }) {
  const reservedWords = new Set(reserved);
  const contextualWords = new Set(contextual);

  // state.closing 是跨行字符串的结束定界符，为空表示不在字符串内。
  function readString(stream, state) {
    if (state.closing === '"""') {
      if (stream.skipTo('"""')) {
        stream.match('"""');
        state.closing = "";
      } else {
        stream.skipToEnd();
      }
      return "string";
    }
    while (!stream.eol()) {
      const next = stream.next();
      if (next === "\\") stream.next();
      else if (next === state.closing) break;
    }
    // 普通字符串不跨行。
    state.closing = "";
    return "string";
  }

  return {
    name: "old8lang",
    startState: () => ({ closing: "" }),
    copyState: (state) => ({ ...state }),
    token(stream, state) {
      if (state.closing) return readString(stream, state);
      if (stream.eatSpace()) return null;
      if (stream.match("//")) {
        stream.skipToEnd();
        return "comment";
      }
      if (stream.sol() && stream.match(/#!?\s*[A-Za-z]/)) {
        stream.skipToEnd();
        return "meta";
      }
      const open = stream.match(/^\$?("""|"|')/);
      if (open) {
        state.closing = open[1];
        return readString(stream, state);
      }
      if (stream.match(/^(\d[\d_]*(\.\d[\d_]*)?([eE][+-]?\d[\d_]*)?)/)) return "number";

      const word = stream.match(/^[\p{L}_][\p{L}\p{N}_]*/u);
      if (!word) {
        stream.next();
        return null;
      }
      const name = word[0];
      const memberAccess = /\.\s*$/.test(stream.string.slice(0, stream.start));
      if (!memberAccess) {
        if (constants.has(name)) return constants.get(name);
        if (reservedWords.has(name)) return "keyword";
        if (typeNames.has(name)) return "typeName";
        // 上下文关键字后面总是跟着名称或左花括号，据此与同名变量区分。
        if (contextualWords.has(name) && stream.match(/^\s*(\{|[\p{L}_])/u, false)) return "keyword";
      }
      if (stream.match(/^\s*\(/, false)) return "variableName.function";
      return /^\p{Lu}/u.test(name) ? "typeName" : "variableName";
    },
    languageData: { commentTokens: { line: "//" }, closeBrackets: { brackets: ["(", "[", "{", '"'] } },
  };
}
