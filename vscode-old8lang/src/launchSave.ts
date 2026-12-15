export interface SaveDocumentLike {
    readonly uri: { readonly scheme: string; toString(): string };
    readonly isUntitled: boolean;
    readonly isDirty: boolean;
    readonly version: number;
    getText(): string;
}

export interface SaveResultInput<TDoc extends SaveDocumentLike> {
    saved: boolean;
    beforeVersion: number;
    beforeText: string;
    opened: readonly TDoc[];
    all: readonly TDoc[];
}

export type SaveFailureReason = 'canceled' | 'not-on-disk' | 'dirty' | 'changed';

export type SaveResult<TDoc extends SaveDocumentLike> =
    | { ok: true; document: TDoc; savedAs: boolean }
    | { ok: false; reason: SaveFailureReason };

/**
 * 解析保存结果。未命名文档另存时 VS Code 会打开一个新的 file 文档，
 * 原 untitled 引用保持不变，因此必须从新打开/当前文档中解析实际保存结果。
 */
export function resolveDocumentSaveResult<TDoc extends SaveDocumentLike>(
    original: TDoc,
    input: SaveResultInput<TDoc>
): SaveResult<TDoc> {
    if (!input.saved) {
        return { ok: false, reason: 'canceled' };
    }

    if (original.isUntitled || original.uri.scheme !== 'file') {
        const match = [...input.opened, ...input.all].find(candidate =>
            candidate !== original &&
            candidate.uri.scheme === 'file' &&
            !candidate.isUntitled &&
            !candidate.isDirty &&
            candidate.getText() === input.beforeText);
        return match
            ? { ok: true, document: match, savedAs: true }
            : { ok: false, reason: 'not-on-disk' };
    }

    if (original.isDirty) {
        return { ok: false, reason: 'dirty' };
    }
    if (original.version !== input.beforeVersion || original.getText() !== input.beforeText) {
        return { ok: false, reason: 'changed' };
    }
    return { ok: true, document: original, savedAs: false };
}
