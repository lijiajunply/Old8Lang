// 代码编辑器：CodeMirror 6 加上 Old8Lang 高亮，打包成 wwwroot/editor.js。
import { defaultKeymap, history, historyKeymap, indentWithTab } from "@codemirror/commands";
import {
  bracketMatching, defaultHighlightStyle, HighlightStyle, indentOnInput, indentUnit, StreamLanguage, syntaxHighlighting,
} from "@codemirror/language";
import { lintGutter, setDiagnostics } from "@codemirror/lint";
import { Compartment, EditorState } from "@codemirror/state";
import {
  drawSelection, EditorView, highlightActiveLine, highlightActiveLineGutter, highlightSpecialChars, keymap, lineNumbers,
} from "@codemirror/view";
import { tags } from "@lezer/highlight";
import { tokenizer } from "./tokenizer.js";

// 颜色由页面的 CSS 变量决定，深浅色切换不需要重建编辑器。
const highlight = HighlightStyle.define([
  { tag: [tags.keyword, tags.modifier], color: "var(--code-keyword)" },
  { tag: [tags.bool, tags.null, tags.number], color: "var(--code-number)" },
  { tag: tags.string, color: "var(--code-string)" },
  { tag: tags.comment, color: "var(--code-comment)", fontStyle: "italic" },
  { tag: tags.typeName, color: "var(--code-type)" },
  { tag: tags.function(tags.variableName), color: "var(--code-function)" },
  { tag: tags.meta, color: "var(--code-comment)" },
]);

const language = (keywords) => StreamLanguage.define(tokenizer(keywords));

/**
 * @param {HTMLElement} parent
 * @param {{ onRun?: () => void, onChange?: () => void }} handlers
 */
export function createEditor(parent, { onRun, onChange } = {}) {
  const languageSlot = new Compartment();
  const view = new EditorView({
    parent,
    state: EditorState.create({
      extensions: [
        lineNumbers(), highlightActiveLineGutter(), highlightSpecialChars(), history(), drawSelection(),
        indentOnInput(), indentUnit.of("    "), bracketMatching(), highlightActiveLine(), lintGutter(),
        languageSlot.of(language({ reserved: [], contextual: [] })),
        syntaxHighlighting(highlight), syntaxHighlighting(defaultHighlightStyle, { fallback: true }),
        EditorView.contentAttributes.of({ "aria-label": "代码，按 Esc 后再按 Tab 可离开编辑器" }),
        EditorView.updateListener.of((update) => { if (update.docChanged) onChange?.(); }),
        keymap.of([
          { key: "Mod-Enter", run: () => { onRun?.(); return true; } },
          ...defaultKeymap, ...historyKeymap, indentWithTab,
        ]),
      ],
    }),
  });

  // 行号从 1 开始，列号从 0 开始；位置未知（行号为 0）时返回 null。
  const offsetOf = ({ line, column }) => {
    if (line < 1 || line > view.state.doc.lines) return null;
    const target = view.state.doc.line(line);
    return Math.min(target.from + Math.max(column, 0), target.to);
  };

  return {
    get text() { return view.state.doc.toString(); },
    set text(value) { view.dispatch({ changes: { from: 0, to: view.state.doc.length, insert: value } }); },

    setKeywords(keywords) { view.dispatch({ effects: languageSlot.reconfigure(language(keywords)) }); },

    showDiagnostics(diagnostics) {
      const marks = [];
      for (const item of diagnostics) {
        const from = offsetOf(item);
        if (from === null) continue;
        const word = view.state.wordAt(from);
        const line = view.state.doc.lineAt(from);
        const to = word && word.to > from ? word.to : Math.min(from + 1, line.to);
        marks.push({ from: Math.min(from, to), to, severity: item.severity.toLowerCase(), message: item.message });
      }
      view.dispatch(setDiagnostics(view.state, marks.sort((a, b) => a.from - b.from)));
    },

    reveal(position) {
      const offset = offsetOf(position);
      if (offset === null) return;
      view.dispatch({ selection: { anchor: offset }, scrollIntoView: true });
      view.focus();
    },

    focus() { view.focus(); },
  };
}
