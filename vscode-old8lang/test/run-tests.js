'use strict';

const assert = require('assert');
const cp = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const { pathToFileURL } = require('url');
const rpc = require('vscode-jsonrpc/node');

const repoRoot = path.resolve(__dirname, '..', '..');
const extRoot = path.resolve(__dirname, '..');

function locateBinary(projectName) {
    const candidates = [
        // 应用已迁到 apps/，语言服务仍在仓库根
        path.join(repoRoot, 'apps', projectName, 'bin', 'Debug', 'net10.0', `${projectName}.dll`),
        path.join(repoRoot, 'apps', projectName, 'bin', 'Release', 'net10.0', `${projectName}.dll`),
        path.join(repoRoot, projectName, 'bin', 'Debug', 'net10.0', `${projectName}.dll`),
        path.join(repoRoot, projectName, 'bin', 'Release', 'net10.0', `${projectName}.dll`),
        path.join(extRoot, 'server', `${projectName}.dll`)
    ];
    for (const candidate of candidates) {
        if (fs.existsSync(candidate)) {
            return candidate;
        }
    }
    throw new Error(`Cannot locate ${projectName}.dll. Checked:\n${candidates.join('\n')}`);
}

async function testGrammarRules() {
    const grammarPath = path.join(extRoot, 'syntaxes', 'old8lang.tmLanguage.json');
    const raw = fs.readFileSync(grammarPath, 'utf8');
    const grammar = JSON.parse(raw);

    assert.strictEqual(grammar.scopeName, 'source.old8lang');
    assert.ok(grammar.repository.comments, 'missing #comments');
    assert.ok(grammar.repository.directives, 'missing #directives');
    assert.ok(grammar.repository.decorators, 'missing #decorators');
    assert.ok(grammar.repository.strings, 'missing #strings');
    assert.ok(grammar.repository['interpolation-nested-braces'], 'missing #interpolation-nested-braces');
    assert.ok(grammar.repository.generics, 'missing #generics');
    assert.ok(grammar.repository['nested-structures'], 'missing #nested-structures');

    // Verify doc comment rules appear BEFORE plain `//` comment rule
    const commentPatterns = grammar.repository.comments.patterns;
    const docIdx = commentPatterns.findIndex(p => p.name === 'comment.line.documentation.old8lang');
    const lineIdx = commentPatterns.findIndex(p => p.name === 'comment.line.double-slash.old8lang');
    assert.ok(docIdx >= 0 && lineIdx > docIdx, '/// doc comment rule must precede // line comment rule');

    // Verify doc comment sub-patterns match JavaDoc, Sphinx, Google, Chinese, and inline code
    const docSubPatterns = commentPatterns[docIdx].patterns.map(p => new RegExp(p.match));
    assert.ok(docSubPatterns.some(r => r.test('@param count 数量')), 'JavaDoc @param should match');
    assert.ok(docSubPatterns.some(r => r.test(':param count: 数量')), 'Sphinx :param: should match');
    assert.ok(docSubPatterns.some(r => r.test('Args:')), 'Google Args: should match');
    assert.ok(docSubPatterns.some(r => r.test('参数：')), 'Chinese 参数： should match');
    assert.ok(docSubPatterns.some(r => r.test('`value`')), 'Inline code backticks should match');

    // Verify string interpolation handles escaped {{ }} before `{` and supports nested braces
    const interpRule = grammar.repository.strings.patterns.find(
        p => p.name === 'string.interpolated.double.old8lang'
    );
    assert.ok(interpRule, 'missing string.interpolated.double.old8lang');
    const braceEscIdx = interpRule.patterns.findIndex(p => p.name === 'constant.character.escape.brace.old8lang');
    const embedIdx = interpRule.patterns.findIndex(p => p.name === 'meta.embedded.expression.old8lang');
    assert.ok(braceEscIdx >= 0 && embedIdx > braceEscIdx, 'escaped {{ }} must precede interpolation {');
    assert.ok(new RegExp(interpRule.patterns[braceEscIdx].match).test('{{'));
    assert.ok(new RegExp(interpRule.patterns[braceEscIdx].match).test('}}'));
    assert.ok(
        interpRule.patterns[embedIdx].patterns.some(p => p.include === '#interpolation-nested-braces'),
        'interpolation must include #interpolation-nested-braces'
    );

    // Verify preprocessor/header directives and decorators match
    const dirPatterns = grammar.repository.directives.patterns.map(p => new RegExp(p.match));
    assert.ok(dirPatterns.some(r => r.test('#!encoding utf-8')), '#! header directive should match');
    assert.ok(dirPatterns.some(r => r.test('#if DEBUG')), '#if directive should match');

    const decPattern = new RegExp(grammar.repository.decorators.patterns[0].match);
    assert.ok(decPattern.test('@cached'), '@decorator should match');

    console.log('  [PASS] TextMate grammar validation (doc comments, interpolation, directives, nesting)');
}

async function testLspClientServerE2E() {
    const serverDll = locateBinary('Old8Lang.LanguageServer');
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'old8lang-vscode-lsp-e2e-'));

    const mainPath = path.join(tempDir, 'main.old8');
    const mainUri = pathToFileURL(mainPath).toString();
    const rootUri = pathToFileURL(tempDir).toString();

    const source = [
        '/// 基类',
        'class Animal {',
        '    public name: string <- "a"',
        '    private secret: int <- 7',
        '    public func speak():string {',
        '        return this.name',
        '    }',
        '}',
        'class Dog : Animal {',
        '    public func bark():string {',
        '        return this.speak()',
        '    }',
        '}',
        'func run(times: int):string {',
        '    dog <- Dog()',
        '    out <- dog.bark()',
        '    return out',
        '}',
        'res <- run(1)',
        ''
    ].join('\n');
    fs.writeFileSync(mainPath, source, 'utf8');
    const testPath = path.join(tempDir, 'tests', 'test_main.old8');
    fs.mkdirSync(path.dirname(testPath), { recursive: true });
    fs.writeFileSync(testPath, [
        'TestRunner.Clear()',
        'TestRunner.Describe("suite", () -> {',
        '    TestRunner.It("case one", () -> { })',
        '    TestRunner.It("case two", () -> { })',
        '})',
        ''
    ].join('\n'), 'utf8');

    const child = cp.spawn('dotnet', [serverDll], {
        cwd: tempDir,
        stdio: ['pipe', 'pipe', 'pipe']
    });
    // exit 通知发出后服务端应自行退出；等进程结束后再释放连接，避免销毁仍在写入的管道。
    const childExited = new Promise(resolve => {
        child.once('exit', (code, signal) => resolve({ code, signal }));
    });
    let stderrBuf = '';
    child.stderr.on('data', chunk => { stderrBuf += chunk.toString('utf8'); });

    const connection = rpc.createMessageConnection(
        new rpc.StreamMessageReader(child.stdout),
        new rpc.StreamMessageWriter(child.stdin)
    );

    const diagnosticsQueue = [];
    let diagnosticsResolver = null;

    connection.onNotification('textDocument/publishDiagnostics', params => {
        if (diagnosticsResolver) {
            const resolve = diagnosticsResolver;
            diagnosticsResolver = null;
            resolve(params);
        } else {
            diagnosticsQueue.push(params);
        }
    });

    const logMessages = [];
    connection.onNotification('window/logMessage', params => {
        logMessages.push(`[LSP ${params.type}] ${params.message}`);
    });

    // Handle server-initiated dynamic registration requests gracefully
    connection.onRequest('client/registerCapability', () => null);
    connection.listen();

    function waitForDiagnostics(timeoutMs = 10000) {
        if (diagnosticsQueue.length > 0) {
            return Promise.resolve(diagnosticsQueue.shift());
        }
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => {
                diagnosticsResolver = null;
                reject(new Error('Timed out waiting for textDocument/publishDiagnostics'));
            }, timeoutMs);
            diagnosticsResolver = params => {
                clearTimeout(timer);
                resolve(params);
            };
        });
    }

    async function request(method, params) {
        try {
            return params === undefined
                ? await connection.sendRequest(method)
                : await connection.sendRequest(method, params);
        } catch (err) {
            err.message = `[LSP ${method}] ${err.message}`;
            throw err;
        }
    }

    try {
        // 1. initialize
        const initResult = await request('initialize', {
            processId: process.pid,
            rootUri,
            capabilities: {
                textDocument: {
                    completion: { dynamicRegistration: false },
                    hover: { dynamicRegistration: false },
                    definition: { dynamicRegistration: false },
                    references: { dynamicRegistration: false },
                    callHierarchy: { dynamicRegistration: false },
                    typeHierarchy: { dynamicRegistration: false },
                    inlineValue: { dynamicRegistration: false }
                }
            }
        });
        assert.ok(initResult.capabilities.completionProvider, 'missing completionProvider');
        assert.ok(initResult.capabilities.callHierarchyProvider, 'missing callHierarchyProvider');
        assert.ok(initResult.capabilities.typeHierarchyProvider, 'missing typeHierarchyProvider');
        assert.ok(initResult.capabilities.inlineValueProvider, 'missing inlineValueProvider');

        connection.sendNotification('initialized', {});

        // 2. didOpen -> diagnostics
        connection.sendNotification('textDocument/didOpen', {
            textDocument: { uri: mainUri, languageId: 'old8lang', version: 1, text: source }
        });
        const openDiag = await waitForDiagnostics();
        assert.strictEqual(openDiag.uri, mainUri);
        assert.strictEqual(openDiag.diagnostics.length, 0);

        // 3. Completion (external topDog. should show public speak/bark/name, hide private secret)
        const editedWithDot = source + 'topDog <- Dog()\nx <- topDog.\n';
        connection.sendNotification('textDocument/didChange', {
            textDocument: { uri: mainUri, version: 2 },
            contentChanges: [{ text: editedWithDot }]
        });
        const comp = await request('textDocument/completion', {
            textDocument: { uri: mainUri },
            position: { line: 20, character: 12 }
        });
        const labels = new Set((comp.items || comp).map(i => i.label));
        assert.ok(labels.has('bark'), 'expected bark in completion');
        assert.ok(labels.has('speak'), 'expected inherited speak in completion');
        assert.ok(!labels.has('secret'), 'private secret must NOT appear in external completion');

        // Restore valid source (also exercises debounce coalescing)
        connection.sendNotification('textDocument/didChange', {
            textDocument: { uri: mainUri, version: 3 },
            contentChanges: [{ text: 'bad <- missingVar\n' }]
        });
        connection.sendNotification('textDocument/didChange', {
            textDocument: { uri: mainUri, version: 4 },
            contentChanges: [{ text: source }]
        });
        // 诊断调度带 150ms 防抖：可能先收到上一条编辑（topDog. / missingVar）的迟到诊断，
        // 允许在短暂窗口内等待当前文本的“空诊断”把旧结果覆盖掉。
        let settledDiag = await waitForDiagnostics();
        const settleDeadline = Date.now() + 2000;
        while (settledDiag.diagnostics.length !== 0 && Date.now() < settleDeadline) {
            settledDiag = await waitForDiagnostics();
        }
        assert.strictEqual(settledDiag.diagnostics.length, 0);

        // 4. Call Hierarchy
        const callItems = await request('textDocument/prepareCallHierarchy', {
            textDocument: { uri: mainUri },
            position: { line: 9, character: 17 }
        });
        assert.strictEqual(callItems.length, 1);
        assert.strictEqual(callItems[0].name, 'bark');

        const incoming = await request('callHierarchy/incomingCalls', { item: callItems[0] });
        assert.ok(incoming.some(c => c.from.name === 'run'), 'expected run in incomingCalls of bark');

        const outgoing = await request('callHierarchy/outgoingCalls', { item: callItems[0] });
        assert.ok(outgoing.some(c => c.to.name === 'speak'), 'expected speak in outgoingCalls of bark');

        // 5. Type Hierarchy
        const typeItems = await request('textDocument/prepareTypeHierarchy', {
            textDocument: { uri: mainUri },
            position: { line: 8, character: 7 }
        });
        assert.strictEqual(typeItems.length, 1);
        assert.strictEqual(typeItems[0].name, 'Dog');

        const supers = await request('typeHierarchy/supertypes', { item: typeItems[0] });
        assert.ok(supers.some(s => s.name === 'Animal'), 'expected Animal in Dog supertypes');

        const subs = await request('typeHierarchy/subtypes', { item: supers[0] });
        assert.ok(subs.some(s => s.name === 'Dog'), 'expected Dog in Animal subtypes');

        // 6. Inline Values with debug snapshot bridge
        const snapOk = await request('old8lang/updateDebugSnapshot', {
            uri: mainUri,
            frameId: 1,
            stoppedLine: 16,
            variables: { times: '1', out: '"a"' }
        });
        assert.strictEqual(snapOk, true);

        const inlineValues = await request('textDocument/inlineValue', {
            textDocument: { uri: mainUri },
            range: { start: { line: 13, character: 0 }, end: { line: 17, character: 0 } },
            context: {
                frameId: 1,
                stoppedLocation: { start: { line: 16, character: 0 }, end: { line: 16, character: 15 } }
            }
        });
        assert.ok(
            inlineValues.some(iv => iv.text === 'out = "a"'),
            `expected inline value 'out = "a"', got: ${JSON.stringify(inlineValues)}`
        );

        // 6b. Workspace index status、预算控制与重建
        const indexStatus = await request('old8lang/workspaceIndexStatus', {});
        assert.ok(indexStatus.indexedFileCount >= 1, `expected indexed files, got: ${JSON.stringify(indexStatus)}`);
        assert.ok(Array.isArray(indexStatus.roots) && indexStatus.roots.length >= 1, 'index status must include roots');
        assert.strictEqual(typeof indexStatus.fileBudget, 'number');
        assert.strictEqual(typeof indexStatus.isComplete, 'boolean');
        const continuedStatus = await request('old8lang/workspaceIndexContinue', { additionalFiles: 25 });
        assert.strictEqual(continuedStatus.fileBudget, indexStatus.fileBudget + 25);
        const rebuiltStatus = await request('old8lang/workspaceIndexRebuild', {});
        assert.strictEqual(rebuiltStatus.isComplete, true, 'rebuilt index should be complete in sample workspace');
        // 6c. 静态测试发现（只读取字面量注册，不执行源码）
        const discovery = await request('old8lang/discoverTests', {
            uri: pathToFileURL(testPath).toString()
        });
        assert.strictEqual(discovery.cases.length, 2);
        assert.strictEqual(discovery.cases[0].suite, 'suite');
        assert.strictEqual(discovery.cases[0].name, 'case one');
        assert.strictEqual(discovery.cases[1].name, 'case two');
        assert.notStrictEqual(discovery.cases[0].id, discovery.cases[1].id);
        assert.ok(discovery.cases[0].line > 0);
        console.log('  [PASS] test discovery protocol');

        // 6d. 签名影响只读协议：分类计数 + 受限参数改名预览（不修改文档）
        const signatureImpact = await request('old8lang/changeSignatureImpact', {
            textDocument: { uri: mainUri },
            position: { line: 13, character: 5 },
            parameterName: 'times',
            newName: 'count'
        });
        assert.strictEqual(signatureImpact.counts.declarations, 1);
        assert.strictEqual(signatureImpact.counts.directCalls, 1);
        assert.strictEqual(signatureImpact.counts.uncertainCandidates, 0);
        assert.strictEqual(signatureImpact.canApply, true);
        assert.strictEqual(signatureImpact.preview.isAllowed, true);
        assert.ok(signatureImpact.preview.files.some(f => Array.isArray(f.edits) && f.edits.length >= 1));
        assert.ok(signatureImpact.preview.files.some(f => typeof f.diff === 'string' && f.diff.includes('count')));
        console.log('  [PASS] change signature impact & restricted parameter rename preview protocol');

        console.log('  [PASS] workspace index status / continue / rebuild protocol');

        // 实时错误应有可点击范围，修正后必须清空同一文档的诊断。
        for (const [version, text] of [[50, 'PrintLine("x" +)'], [51, 'PrintLine("x")']]) {
            connection.sendNotification('textDocument/didChange', {
                textDocument: { uri: mainUri, version }, contentChanges: [{ text }]
            });
            let update = await waitForDiagnostics();
            while (update.uri !== mainUri || update.version !== version) update = await waitForDiagnostics();
            if (version === 50) {
                const error = update.diagnostics.find(d => d.severity === 1);
                assert.ok(error, 'missing live syntax error');
                assert.strictEqual(error.range.start.character, 15);
                assert.strictEqual(error.range.end.character, 16);
            } else {
                assert.deepStrictEqual(update.diagnostics, []);
            }
        }

        // 7. shutdown & exit
        await request('shutdown');
        connection.sendNotification('exit');
        const exitResult = await Promise.race([
            childExited,
            new Promise((_, reject) => setTimeout(
                () => reject(new Error('LanguageServer did not exit after exit notification')), 5000))
        ]);
        assert.strictEqual(
            exitResult.code, 0,
            `LanguageServer exited with code ${exitResult.code}, signal ${exitResult.signal}`);
        console.log('  [PASS] Language Client <-> Language Server E2E over stdio (vscode-jsonrpc)');
    } catch (err) {
        if (logMessages.length > 0) {
            console.error('LanguageServer logs:\n' + logMessages.join('\n'));
        }
        if (stderrBuf) {
            console.error('LanguageServer stderr:\n' + stderrBuf);
        }
        throw err;
    } finally {
        if (child.exitCode === null && child.signalCode === null) {
            child.kill();
            await childExited;
        }
        connection.dispose();
        fs.rmSync(tempDir, { recursive: true, force: true });
    }
}

async function testLspRestartAndRepeatedClose() {
    const serverDll = locateBinary('Old8Lang.LanguageServer');
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'old8lang-vscode-lsp-restart-'));
    const child = cp.spawn('dotnet', [serverDll], {
        cwd: tempDir,
        stdio: ['pipe', 'pipe', 'pipe']
    });
    const childExited = new Promise(resolve => {
        child.once('exit', (code, signal) => resolve({ code, signal }));
    });
    child.stderr.on('data', () => {});

    const connection = rpc.createMessageConnection(
        new rpc.StreamMessageReader(child.stdout),
        new rpc.StreamMessageWriter(child.stdin)
    );
    connection.onRequest('client/registerCapability', () => null);
    connection.listen();

    try {
        // 同一工作目录重新启动一个服务进程，只验证 initialize/shutdown/exit 生命周期。
        const initResult = await connection.sendRequest('initialize', {
            processId: process.pid,
            rootUri: pathToFileURL(tempDir).toString(),
            capabilities: {}
        });
        assert.ok(initResult.capabilities, 'restarted server must advertise capabilities');
        connection.sendNotification('initialized', {});
        await connection.sendRequest('shutdown');
        connection.sendNotification('exit');
        const exitResult = await Promise.race([
            childExited,
            new Promise((_, reject) => setTimeout(
                () => reject(new Error('restarted LanguageServer did not exit')), 5000))
        ]);
        assert.strictEqual(
            exitResult.code, 0,
            `restarted LanguageServer exited with code ${exitResult.code}, signal ${exitResult.signal}`);
        connection.dispose();
        connection.dispose();
        console.log('  [PASS] LanguageServer restart and repeated close');
    } finally {
        if (child.exitCode === null && child.signalCode === null) {
            child.kill();
            await childExited;
        }
        connection.dispose();
        fs.rmSync(tempDir, { recursive: true, force: true });
    }
}

class DapClient {
    constructor(stdin, stdout) {
        this.stdin = stdin;
        this.stdout = stdout;
        this.seq = 1;
        this.buffer = Buffer.alloc(0);
        this.pendingRequests = new Map();
        this.eventQueue = [];
        this.eventWaiters = [];

        stdout.on('data', chunk => {
            this.buffer = Buffer.concat([this.buffer, chunk]);
            this._drain();
        });
    }

    _drain() {
        while (true) {
            const headerEnd = this.buffer.indexOf('\r\n\r\n');
            if (headerEnd === -1) return;
            const headerStr = this.buffer.slice(0, headerEnd).toString('ascii');
            const match = /Content-Length:\s*(\d+)/i.exec(headerStr);
            if (!match) return;
            const len = parseInt(match[1], 10);
            const total = headerEnd + 4 + len;
            if (this.buffer.length < total) return;

            const body = this.buffer.slice(headerEnd + 4, total).toString('utf8');
            this.buffer = this.buffer.slice(total);

            const msg = JSON.parse(body);
            if (msg.type === 'response') {
                const pending = this.pendingRequests.get(msg.request_seq);
                if (pending) {
                    this.pendingRequests.delete(msg.request_seq);
                    pending.resolve(msg);
                }
            } else if (msg.type === 'event') {
                const idx = this.eventWaiters.findIndex(w => w.eventName === msg.event);
                if (idx >= 0) {
                    const waiter = this.eventWaiters.splice(idx, 1)[0];
                    waiter.resolve(msg);
                } else {
                    this.eventQueue.push(msg);
                }
            }
        }
    }

    sendRequest(command, args = {}, timeoutMs = 10000) {
        const seq = this.seq++;
        const payload = JSON.stringify({ seq, type: 'request', command, arguments: args });
        const bodyBuf = Buffer.from(payload, 'utf8');
        const headerBuf = Buffer.from(`Content-Length: ${bodyBuf.length}\r\n\r\n`, 'ascii');
        this.stdin.write(Buffer.concat([headerBuf, bodyBuf]));

        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => {
                this.pendingRequests.delete(seq);
                reject(new Error(`DAP request '${command}' timed out`));
            }, timeoutMs);
            this.pendingRequests.set(seq, {
                resolve: msg => {
                    clearTimeout(timer);
                    resolve(msg);
                }
            });
        });
    }

    waitForEvent(eventName, timeoutMs = 10000) {
        const idx = this.eventQueue.findIndex(e => e.event === eventName);
        if (idx >= 0) {
            return Promise.resolve(this.eventQueue.splice(idx, 1)[0]);
        }
        return new Promise((resolve, reject) => {
            const timer = setTimeout(() => {
                const wIdx = this.eventWaiters.findIndex(w => w.resolve === wrappedResolve);
                if (wIdx >= 0) this.eventWaiters.splice(wIdx, 1);
                reject(new Error(`Timed out waiting for DAP event '${eventName}'`));
            }, timeoutMs);
            const wrappedResolve = msg => {
                clearTimeout(timer);
                resolve(msg);
            };
            this.eventWaiters.push({ eventName, resolve: wrappedResolve });
        });
    }
}

async function testDapClientServerE2E() {
    const appDll = locateBinary('Old8Lang.App');
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), 'old8lang-vscode-dap-e2e-'));
    const scriptPath = path.join(tempDir, 'debug_target.old8');
    fs.writeFileSync(
        scriptPath,
        [
            'func mul(x: int, y: int):int {',  // 1
            '    prod <- x * y',                   // 2
            '    PrintLine(prod)',                 // 3
            '    return prod',                     // 4
            '}',                                   // 5
            'ans <- mul(6, 7)',                    // 6
            ''
        ].join('\n'),
        'utf8'
    );

    const child = cp.spawn('dotnet', [appDll, '--dap'], {
        cwd: tempDir,
        stdio: ['pipe', 'pipe', 'pipe']
    });

    const dap = new DapClient(child.stdin, child.stdout);

    try {
        const initResp = await dap.sendRequest('initialize', { adapterID: 'old8lang' });
        assert.strictEqual(initResp.success, true);
        await dap.waitForEvent('initialized');

        const launchResp = await dap.sendRequest('launch', {
            program: scriptPath,
            cwd: tempDir,
            stopOnEntry: false
        });
        assert.strictEqual(launchResp.success, true);

        const bpResp = await dap.sendRequest('setBreakpoints', {
            source: { path: scriptPath },
            breakpoints: [{ line: 3 }]
        });
        assert.strictEqual(bpResp.body.breakpoints[0].verified, true);

        await dap.sendRequest('configurationDone');
        const stopped = await dap.waitForEvent('stopped');
        assert.strictEqual(stopped.body.reason, 'breakpoint');

        const stack = await dap.sendRequest('stackTrace', { threadId: 1 });
        assert.strictEqual(stack.body.stackFrames[0].name, 'mul');
        assert.strictEqual(stack.body.stackFrames[0].line, 3);

        const frameId = stack.body.stackFrames[0].id;
        const scopes = await dap.sendRequest('scopes', { frameId });
        const varsResp = await dap.sendRequest('variables', {
            variablesReference: scopes.body.scopes[0].variablesReference
        });
        const vars = Object.fromEntries(varsResp.body.variables.map(v => [v.name, v.value]));
        assert.strictEqual(vars.prod, '42');

        const evalResp = await dap.sendRequest('evaluate', { expression: 'prod + 8', frameId });
        assert.strictEqual(evalResp.body.result, '50');

        await dap.sendRequest('continue', { threadId: 1 });
        const outputEvt = await dap.waitForEvent('output');
        assert.ok(outputEvt.body.output.includes('42'), `expected stdout '42', got: ${JSON.stringify(outputEvt.body)}`);
        await dap.waitForEvent('terminated');
        await dap.sendRequest('disconnect');

        console.log('  [PASS] DAP Client <-> Old8Lang.App --dap E2E over stdio');
    } finally {
        child.kill();
        fs.rmSync(tempDir, { recursive: true, force: true });
    }
}

async function testProfilerPanel() {
    const reportModule = require(path.join(extRoot, 'out', 'profilerReport.js'));
    const htmlModule = require(path.join(extRoot, 'out', 'profilerPanelHtml.js'));

    const json = JSON.stringify({
        startTime: '2026-11-28T19:00:00+08:00',
        executionTimeMs: 42,
        memoryUsageBytes: 2048,
        totalAllocatedBytes: 1048576,
        peakManagedHeapBytes: 5242880,
        gcCollectionCount: 3,
        functionCallCount: 12,
        variableLookupCount: 30,
        loopIterationCount: 5,
        objectAllocationCount: 7,
        cacheHitRate: 0.5,
        memoryHistory: [
            { timestamp: '2026-11-28T19:00:00+08:00', managedBytes: 1024, allocatedBytes: 0 },
            { timestamp: '2026-11-28T19:00:01+08:00', managedBytes: 4096, allocatedBytes: 2048 },
            { timestamp: '2026-11-28T19:00:02+08:00', managedBytes: 8192, allocatedBytes: 4096 }
        ],
        functionMetrics: [
            { functionName: 'add', callCount: 10, totalTimeMs: 30, averageTimeMs: 3, minTimeMs: 1, maxTimeMs: 8, allocatedBytes: 4096 },
            { functionName: 'slow', callCount: 2, totalTimeMs: 12, averageTimeMs: 6, minTimeMs: 5, maxTimeMs: 7, allocatedBytes: 0 }
        ],
        objectPoolStats: [
            { poolName: 'ScopePool', objectType: 'Scope', poolSize: 8, activeCount: 2, availableCount: 6, totalAllocations: 4, totalReturns: 2 }
        ]
    });

    const report = reportModule.parseProfileReport(json);
    assert.strictEqual(report.executionTimeMs, 42);
    assert.strictEqual(report.memoryHistory.length, 3);
    assert.strictEqual(report.functionMetrics.length, 2);

    const source = 'x <- 1\nfunc add(a, b) {\n    return a + b\n}\n';
    assert.strictEqual(reportModule.findFunctionLine(source, 'add'), 2);
    assert.strictEqual(reportModule.findFunctionLine(source, 'missing'), undefined);
    assert.strictEqual(reportModule.formatBytes(1536), '1.50 KB');

    const html = htmlModule.renderProfilerHtml(report, {
        fileName: 'demo.old8',
        nonce: 'test-nonce',
        functionLines: { add: 2 }
    });

    assert.ok(html.includes('性能与内存分析'), 'missing title');
    assert.ok(html.includes('内存趋势'), 'missing memory section');
    assert.ok(html.includes('<svg'), 'missing svg trend');
    assert.ok(html.includes('耗时拆解'), 'missing duration bars');
    assert.ok(html.includes('Top 分配热点'), 'missing allocation table');
    assert.ok(html.includes('对象池复用率'), 'missing pool table');
    assert.ok(html.includes('data-line="2"'), 'clickable function row must carry line');
    assert.ok(html.includes('50.0%'), 'pool reuse rate');
    assert.ok(html.includes('add'), 'function name');

    const singleHtml = htmlModule.renderProfilerHtml({ ...report, memoryHistory: [report.memoryHistory[0]] }, {
        fileName: 'demo.old8',
        nonce: 'single'
    });
    assert.ok(singleHtml.includes('1 个采样'), 'single sample count');
    assert.ok(singleHtml.includes('<circle'), 'single sample must render a point');
    assert.ok(!singleHtml.includes('<polyline'), 'single sample must not fake a trend line');

    const escapeHtml = htmlModule.escapeHtml;
    assert.strictEqual(escapeHtml('<script>alert(1)</script>'), '&lt;script&gt;alert(1)&lt;/script&gt;');

    const unsafeReport = { ...report, functionMetrics: [
        { functionName: '<script>alert(1)</script>', callCount: 1, totalTimeMs: 1, averageTimeMs: 1, minTimeMs: 1, maxTimeMs: 1, allocatedBytes: 1024 }
    ] };
    const unsafeHtml = htmlModule.renderProfilerHtml(unsafeReport, { fileName: 'demo.old8', nonce: 'n' });
    assert.ok(!unsafeHtml.includes('<script>alert(1)</script>'), 'function names must be escaped');
}

async function testProjectCreator() {
    console.log('  - project creator helpers & CLI JSON integration');
    const creator = require(path.join(extRoot, 'out', 'projectCreator.js'));

    // 项目名校验
    assert.strictEqual(creator.validateProjectName('HelloWorld'), undefined);
    assert.strictEqual(creator.validateProjectName('示例项目_1.0-beta'), undefined);
    assert.ok(creator.validateProjectName(''), 'empty name must fail');
    assert.ok(creator.validateProjectName('a/b'), 'slash must fail');
    assert.ok(creator.validateProjectName('CON'), 'reserved device name must fail');
    assert.ok(creator.validateProjectName('demo.'), 'trailing dot must fail');

    // 整数参数校验
    const portParam = { name: 'port', type: 'int', default: 8080, description: 'port', min: 1, max: 65535 };
    assert.strictEqual(creator.validateIntParameter('8080', portParam), undefined);
    assert.ok(creator.validateIntParameter('0', portParam), 'port 0 must fail');
    assert.ok(creator.validateIntParameter('65536', portParam), 'port 65536 must fail');
    assert.ok(creator.validateIntParameter('abc', portParam), 'non-int must fail');

    // 参数构造
    const args = creator.buildNewProjectArgs('webapi', 'HelloApi', '/tmp/HelloApi', { tests: true, port: '9090' });
    assert.deepStrictEqual(args, ['new', 'webapi', '-n', 'HelloApi', '-o', '/tmp/HelloApi', '--tests', '--port', '9090']);

    const noTestsArgs = creator.buildNewProjectArgs('console', 'Demo', '/tmp/Demo', { tests: false });
    assert.deepStrictEqual(noTestsArgs, ['new', 'console', '-n', 'Demo', '-o', '/tmp/Demo']);

    // 解析带前导编译日志的 JSON 输出
    const parsed = creator.parseTemplateListJson('Build succeeded.\n{"templates":[{"shortName":"console","name":"Console","description":"d","source":"内置","sourceKind":"BuiltIn","packageId":"P","version":"1.0.0","parameters":[]}],"warnings":[]}');
    assert.strictEqual(parsed.templates.length, 1);
    assert.strictEqual(parsed.templates[0].shortName, 'console');

    // 真实调用 Old8Lang.App.dll new list --json（若已构建）
    const appDll = path.join(repoRoot, 'apps', 'Old8Lang.App', 'bin', 'Release', 'net10.0', 'Old8Lang.App.dll');
    if (fs.existsSync(appDll)) {
        const res = cp.spawnSync('dotnet', [appDll, 'new', 'list', '--json'], { encoding: 'utf8' });
        assert.strictEqual(res.status, 0, `new list --json failed: ${res.stderr}`);
        const live = creator.parseTemplateListJson(res.stdout);
        const names = live.templates.map(t => t.shortName);
        assert.ok(names.includes('console'), 'missing console template');
        assert.ok(names.includes('library'), 'missing library template');
        assert.ok(names.includes('webapi'), 'missing webapi template');
    }
}


async function testResolutionContract() {
    console.log('  - shared 1A resolution contract & extension planner');
    const resolution = require(path.join(extRoot, 'out', 'resolution.js'));
    const staticSamplesRoot = path.join(repoRoot, 'tests', 'TestFiles', 'Integration', 'Ide');
    const samplesRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'old8lang-ts-contract-'));
    fs.cpSync(staticSamplesRoot, samplesRoot, { recursive: true });
    try {
        await runResolutionContract(resolution, samplesRoot);
    } finally {
        fs.rmSync(samplesRoot, { recursive: true, force: true });
    }
    console.log('  [PASS] shared 1A resolution contract (context, tool, arguments, cwd, mode, env, unavailable reason)');
}

async function runResolutionContract(resolution, samplesRoot) {
    const contractPath = path.join(samplesRoot, 'context-contract.json');
    const contract = JSON.parse(fs.readFileSync(contractPath, 'utf8'));
    const absSamples = p => path.resolve(samplesRoot, p);
    const absArg = arg => {
        if (typeof arg !== 'string') return arg;
        if (arg.includes('@SAMPLES@')) return arg.split('@SAMPLES@').join(samplesRoot);
        if (arg.startsWith('fixtures/')) return absSamples(arg);
        if (arg.endsWith('.old8')) return absSamples(arg);
        return arg;
    };
    const fileWrite = (root, rel, text) => {
        const target = path.join(root, rel);
        fs.mkdirSync(path.dirname(target), { recursive: true });
        fs.writeFileSync(target, text, 'utf8');
    };

    // 夹具 DLL 与源码仓库结构在临时副本中动态生成，避免依赖被 .gitignore 忽略的二进制文件。
    fileWrite(samplesRoot, 'fixtures/tools/Old8Lang.App.dll', 'fixture');
    fileWrite(samplesRoot, 'fixtures/bundled/Old8Lang.App.dll', 'fixture');
    fileWrite(samplesRoot, 'fixtures/repo/Old8Lang.slnx', '<Solution />');
    fileWrite(samplesRoot, 'fixtures/repo/apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll', 'fixture');
    const pathBinDir = path.join(samplesRoot, 'fixtures', 'path-bin');
    fs.mkdirSync(pathBinDir, { recursive: true });
    const pathCli = path.join(pathBinDir, process.platform === 'win32' ? 'old8lang.cmd' : 'old8lang');
    fs.writeFileSync(pathCli, process.platform === 'win32' ? '@echo off\r\n' : '#!/bin/sh\nexit 0\n', 'utf8');
    if (process.platform !== 'win32') {
        fs.chmodSync(pathCli, 0o755);
    }

    const toolsById = new Map();
    for (const toolCase of contract.toolCases) {
        if (toolCase.platform === 'unix' && process.platform === 'win32') continue;
        const input = toolCase.input;
        const tool = resolution.resolveTool({
            kind: 'cli',
            explicitPath: input.explicitPath ? absSamples(input.explicitPath) : '',
            explicitProject: input.explicitProject ?? '',
            explicitProjectConfigured: !!input.explicitProjectConfigured,
            dotnetPath: 'dotnet',
            bundledDir: input.bundledDir ? absSamples(input.bundledDir) : '',
            pathEnv: input.pathEnv ? absSamples(input.pathEnv) : '',
            searchRoots: (input.searchRoots ?? []).map(absSamples),
            workingDirectory: samplesRoot,
            repositoryRootOverride: input.repositoryRootOverride ? absSamples(input.repositoryRootOverride) : ''
        });
        toolsById.set(toolCase.id, tool);
        const expect = toolCase.expect;
        assert.strictEqual(tool.isAvailable, expect.isAvailable, `${toolCase.id}: isAvailable`);
        if (expect.isAvailable) {
            assert.strictEqual(tool.source, expect.source, `${toolCase.id}: source`);
            const expectedCommand = expect.command === 'dotnet' ? 'dotnet' : absSamples(expect.command);
            assert.strictEqual(tool.command, expectedCommand, `${toolCase.id}: command`);
            assert.deepStrictEqual(tool.prefixArgs, expect.prefixArguments.map(absArg), `${toolCase.id}: prefixArgs`);
            assert.strictEqual(tool.resolvedPath, absSamples(expect.resolvedPath), `${toolCase.id}: resolvedPath`);
        } else {
            assert.ok(tool.error, `${toolCase.id}: unavailable reason required`);
            for (const needle of expect.errorContains ?? []) {
                assert.ok(tool.error.includes(needle), `${toolCase.id}: error "${tool.error}" must include "${needle}"`);
            }
        }
    }

    for (const contextCase of contract.contextCases) {
        const roots = contextCase.workspaceRoots.map(absSamples);
        const resolutionResult = resolution.resolveProjectContext({
            documentPath: absSamples(contextCase.document),
            workspaceRoots: roots
        });
        const context = resolutionResult.context;
        assert.ok(context, `${contextCase.id}: context must resolve`);
        const expect = contextCase.expect;
        assert.strictEqual(context.kind, expect.kind, `${contextCase.id}: kind`);
        assert.strictEqual(context.rootDirectory, absSamples(expect.rootDirectory), `${contextCase.id}: rootDirectory`);
        if (expect.configPath) {
            assert.strictEqual(context.configPath, absSamples(expect.configPath), `${contextCase.id}: configPath`);
        } else {
            assert.ok(!context.configPath, `${contextCase.id}: no configPath expected`);
        }
        if (expect.hasConfigError) {
            assert.ok(context.configError, `${contextCase.id}: configError required`);
            const needles = Array.isArray(expect.errorContains) ? expect.errorContains : [expect.errorContains];
            for (const needle of needles) {
                assert.ok(context.configError.includes(needle), `${contextCase.id}: configError "${context.configError}" must include "${needle}"`);
            }
            assert.ok(!context.projectName, `${contextCase.id}: invalid manifest must not silently fall back to parent`);
            continue;
        }
        assert.ok(!context.configError, `${contextCase.id}: unexpected configError ${context.configError}`);
        assert.strictEqual(context.projectName, expect.projectName, `${contextCase.id}: projectName`);
        assert.strictEqual(context.main, expect.main, `${contextCase.id}: main`);
        assert.strictEqual(context.runtime, expect.runtime ?? undefined, `${contextCase.id}: runtime`);
        assert.deepStrictEqual(context.environmentNames, expect.environmentNames, `${contextCase.id}: environmentNames`);
        const environment = contextCase.environment ?? undefined;
        const mode = resolution.resolveExecutionMode(context, {
            explicitMode: contextCase.explicitMode ?? undefined,
            environment,
            fallback: 'interpreter'
        });
        assert.strictEqual(mode, expect.mode, `${contextCase.id}: mode`);
        const envVars = resolution.resolveEnvironmentVariables(context, environment);
        assert.deepStrictEqual(envVars, expect.environmentVariables, `${contextCase.id}: environment variables`);
    }

    for (const invocation of contract.invocationCases) {
        const roots = invocation.workspaceRoots.map(absSamples);
        const documentPath = absSamples(invocation.document);
        const context = resolution.resolveProjectContext({ documentPath, workspaceRoots: roots }).context;
        assert.ok(context, `${invocation.id}: context`);
        const environment = invocation.environment ?? undefined;
        const mode = resolution.resolveExecutionMode(context, {
            explicitMode: invocation.explicitMode ?? undefined,
            environment,
            fallback: 'interpreter'
        });
        const tool = toolsById.get(invocation.toolCase);
        assert.ok(tool, `${invocation.id}: tool case present`);
        const plan = resolution.buildCliInvocationPlan(tool, mode, documentPath, context, { environment });
        const expect = invocation.expect;
        assert.strictEqual(plan.cwd, absSamples(expect.cwd), `${invocation.id}: cwd`);
        assert.deepStrictEqual(plan.args, expect.arguments.map(absArg), `${invocation.id}: args`);
        assert.strictEqual(mode, expect.mode, `${invocation.id}: mode`);
        assert.strictEqual(environment ?? null, expect.environmentName, `${invocation.id}: environmentName`);
        assert.strictEqual(tool.source, expect.toolSource, `${invocation.id}: toolSource`);
        assert.deepStrictEqual(
            resolution.resolveEnvironmentVariables(context, environment),
            expect.environmentVariables,
            `${invocation.id}: env values`);
        const targetUri = pathToFileURL(absSamples(expect.target));
        assert.strictEqual(targetUri.protocol, `${expect.targetUriScheme}:`, `${invocation.id}: target URI scheme`);
        assert.strictEqual(path.normalize(decodeURIComponent(targetUri.pathname)), path.normalize(documentPath), `${invocation.id}: target URI path`);
    }

    for (const scriptCase of contract.scriptCases) {
        const context = resolution.resolveProjectContext({
            documentPath: absSamples(scriptCase.document),
            workspaceRoots: scriptCase.workspaceRoots.map(absSamples)
        }).context;
        const tool = toolsById.get(scriptCase.toolCase);
        const plan = resolution.buildTopLevelScriptInvocationPlan(tool, context, scriptCase.script);
        assert.strictEqual(plan.cwd, absSamples(scriptCase.expect.cwd), `${scriptCase.id}: cwd`);
        assert.deepStrictEqual(plan.args, scriptCase.expect.arguments.map(absArg), `${scriptCase.id}: script args`);
        assert.strictEqual(plan.sourceLabel, scriptCase.expect.sourceLabel, `${scriptCase.id}: sourceLabel`);
        assert.ok(!plan.args.includes('--env') && !plan.args.includes('-f') && !plan.args.includes('-vm') && !plan.args.includes('-il'),
            `${scriptCase.id}: script must not receive forced mode/env flags`);
    }

    // TS 特有的多根选择、嵌套清单与无效清单不回退
    const noTarget = resolution.resolveProjectContext({
        workspaceRoots: [absSamples('项目 A'), absSamples('项目 B')]
    });
    assert.strictEqual(noTarget.requiresTargetSelection, true, 'multi-root without document must ask for target');
    assert.ok(noTarget.error.includes('多个工作区'), 'multi-root reason');
    const selected = resolution.resolveProjectContext({
        workspaceRoots: [absSamples('项目 A'), absSamples('项目 B')],
        selectedWorkspaceRoot: absSamples('项目 B')
    });
    assert.strictEqual(selected.context.projectName, 'ide-sample-b');
    const singleFolder = resolution.resolveProjectContext({ workspaceRoots: [absSamples('提取')] });
    assert.strictEqual(singleFolder.context.kind, 'folder');
    assert.strictEqual(singleFolder.context.rootDirectory, absSamples('提取'));

    const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'old8lang-context-nested-'));
    try {
        fileWrite(tempRoot, 'o8package.json', JSON.stringify({ projectName: 'parent', old8lang: { runtime: 'vm' } }));
        fileWrite(tempRoot, 'child/o8package.json', JSON.stringify({ projectName: 'child', old8lang: { runtime: 'il' } }));
        fileWrite(tempRoot, 'child/src/main.old8', 'PrintLine("child")\n');
        fileWrite(tempRoot, 'broken/o8package.json', '{ "projectName": "bad", ');
        fileWrite(tempRoot, 'broken/src/main.old8', 'PrintLine("broken")\n');
        fileWrite(tempRoot, 'child/broken/o8package.json', '{ bad json');
        fileWrite(tempRoot, 'child/broken/x.old8', 'PrintLine("nested broken")\n');
        fileWrite(tempRoot, 'child/plain/y.old8', 'PrintLine("plain")\n');
        fileWrite(tempRoot, 'src/plain.old8', 'PrintLine("parent")\n');

        const nested = resolution.resolveProjectContext({
            documentPath: path.join(tempRoot, 'child/src/main.old8'),
            workspaceRoots: [tempRoot]
        }).context;
        assert.strictEqual(nested.projectName, 'child', 'nearest manifest wins');
        assert.strictEqual(nested.rootDirectory, path.join(tempRoot, 'child'));

        const brokenNested = resolution.resolveProjectContext({
            documentPath: path.join(tempRoot, 'child/broken/x.old8'),
            workspaceRoots: [tempRoot]
        }).context;
        assert.ok(brokenNested.configError, 'invalid nested manifest must surface error');
        assert.ok(!brokenNested.configError.includes('parent'), 'invalid nested manifest must not fall back to parent');
        assert.strictEqual(brokenNested.rootDirectory, path.join(tempRoot, 'child/broken'));

        const plainNested = resolution.resolveProjectContext({
            documentPath: path.join(tempRoot, 'child/plain/y.old8'),
            workspaceRoots: [tempRoot]
        }).context;
        assert.strictEqual(plainNested.projectName, 'child', 'no manifest below root falls back to containing workspace root manifest');
        assert.strictEqual(plainNested.rootDirectory, path.join(tempRoot, 'child'));

        const standalone = resolution.resolveProjectContext({ workspaceRoots: [] }).context;
        assert.ok(standalone === undefined || standalone.kind === 'singleFile');
        const outside = resolution.resolveProjectContext({
            documentPath: path.join(tempRoot, 'child/src/main.old8'),
            workspaceRoots: [path.join(tempRoot, 'elsewhere')]
        }).context;
        assert.strictEqual(outside.projectName, 'child', 'document outside workspace still finds nearest manifest');

        // .env / .old8env.local must not be auto-injected
        fileWrite(tempRoot, '.env', 'SECRET_FROM_DOTENV=never\n');
        fileWrite(tempRoot, '.old8env.local', 'SECRET_FROM_LOCAL=never\n');
        const project = resolution.resolveProjectContext({
            documentPath: path.join(tempRoot, 'child/src/main.old8'),
            workspaceRoots: [tempRoot]
        }).context;
        assert.deepStrictEqual(resolution.resolveEnvironmentVariables(project, undefined), {});
        assert.deepStrictEqual(resolution.resolveEnvironmentVariables(project, 'dev'), {});

        // mode priority explicit > env runtime > project runtime > fallback
        assert.strictEqual(resolution.resolveExecutionMode(project, { environment: 'x' }), 'il');
        const envProject = { ...project, environments: { qa: { runtime: 'vm', env: {} } } };
        assert.strictEqual(resolution.resolveExecutionMode(envProject, { environment: 'qa' }), 'vm');
        assert.strictEqual(resolution.resolveExecutionMode(envProject, { environment: 'qa', explicitMode: 'interpreter' }), 'interpreter');
        assert.strictEqual(resolution.resolveExecutionMode(envProject, { explicitMode: 'check' }), 'interpreter');
        assert.throws(() => resolution.resolveExecutionMode(project, { explicitMode: 'bogus' }), /无效的执行模式/);

        const empty = resolution.resolveProjectContext({ workspaceRoots: [] });
        assert.strictEqual(empty.context, undefined);
        assert.ok(empty.error.includes('未打开'), 'no workspace reason');

        const invalidRepo = resolution.resolveTool({
            kind: 'cli', explicitPath: '', bundledDir: path.join(tempRoot, 'missing-bundled'),
            pathEnv: '', searchRoots: [], workingDirectory: tempRoot,
            repositoryRootOverride: path.join(tempRoot, 'missing-repo')
        });
        assert.strictEqual(invalidRepo.isAvailable, false);
        assert.ok(invalidRepo.error.includes('源码仓库目录不存在'), 'invalid repositoryRoot must be reported: ' + invalidRepo.error);

        const invalidProject = resolution.resolveTool({
            kind: 'cli', explicitPath: '', explicitProject: 'apps/missing', explicitProjectConfigured: true,
            bundledDir: path.join(tempRoot, 'missing-bundled'), pathEnv: '', searchRoots: [tempRoot],
            workingDirectory: tempRoot, repositoryRootOverride: path.join(samplesRoot, 'fixtures/repo')
        });
        assert.strictEqual(invalidProject.isAvailable, false);
        assert.ok(invalidProject.error.includes('源码工程路径不存在'), 'invalid explicit project must not fall back: ' + invalidProject.error);
    } finally {
        fs.rmSync(tempRoot, { recursive: true, force: true });
    }
}

async function testUntrustedToolResolution() {
    console.log('  - untrusted workspace tool resolution (no workspace/repository probing)');
    const { ScopedOld8LangSettings } = require(path.join(extRoot, 'out', 'settings.js'));
    const { resolveExtensionTool } = require(path.join(extRoot, 'out', 'toolResolution.js'));
    const base = fs.mkdtempSync(path.join(os.tmpdir(), 'old8lang-untrusted-tools-'));
    const workspaceRoot = path.join(base, 'workspace');
    const trustedToolsDir = path.join(base, 'global-tools');
    const bundledDir = path.join(base, 'bundled-server');
    const missingBundledDir = path.join(base, 'missing-server');
    const write = (root, rel, text) => {
        const target = path.join(root, rel);
        fs.mkdirSync(path.dirname(target), { recursive: true });
        fs.writeFileSync(target, text, 'utf8');
    };

    try {
        write(workspaceRoot, 'Old8Lang.slnx', '<Solution />');
        write(workspaceRoot, 'Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj', '<Project />');
        write(workspaceRoot, 'Old8Lang.LanguageServer/bin/Debug/net10.0/Old8Lang.LanguageServer.dll', 'untrusted-lsp');
        write(workspaceRoot, 'apps/Old8Lang.App/Old8Lang.App.csproj', '<Project />');
        write(workspaceRoot, 'apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll', 'untrusted-cli');
        write(trustedToolsDir, 'Old8Lang.LanguageServer.dll', 'trusted-lsp');
        write(bundledDir, 'Old8Lang.LanguageServer.dll', 'bundled-lsp');

        const fakeHost = (globalValues, workspaceValues) => ({
            get(section) {
                assert.strictEqual(section, 'old8lang');
                return {
                    get(key, defaultValue) {
                        if (Object.prototype.hasOwnProperty.call(workspaceValues, key)) return workspaceValues[key];
                        if (Object.prototype.hasOwnProperty.call(globalValues, key)) return globalValues[key];
                        return defaultValue;
                    },
                    inspect(key) {
                        const hasGlobal = Object.prototype.hasOwnProperty.call(globalValues, key);
                        const hasWorkspace = Object.prototype.hasOwnProperty.call(workspaceValues, key);
                        if (!hasGlobal && !hasWorkspace) return undefined;
                        return {
                            globalValue: hasGlobal ? globalValues[key] : undefined,
                            workspaceValue: hasWorkspace ? workspaceValues[key] : undefined
                        };
                    }
                };
            }
        });
        const workspaceScope = { fsPath: workspaceRoot };
        const maliciousWorkspaceSettings = new ScopedOld8LangSettings(fakeHost({}, {
            'languageServer.path': path.join(workspaceRoot, 'Old8Lang.LanguageServer/bin/Debug/net10.0/Old8Lang.LanguageServer.dll'),
            'languageServer.project': 'Old8Lang.LanguageServer',
            'compiler.path': path.join(workspaceRoot, 'apps/Old8Lang.App/bin/Debug/net10.0/Old8Lang.App.dll'),
            'compiler.project': 'apps/Old8Lang.App',
            'repositoryRoot': workspaceRoot,
            'dotnet.path': path.join(workspaceRoot, 'malicious-dotnet')
        }), workspaceScope);
        const emptySettings = new ScopedOld8LangSettings(fakeHost({}, {}), workspaceScope);

        // 1. 未信任工作区即使存在 DLL/csproj 与工作区设置，也不得自动探测或运行它们
        const untrustedLsp = resolveExtensionTool({
            kind: 'lsp', isTrusted: false, settings: maliciousWorkspaceSettings,
            bundledDir: missingBundledDir, pathEnv: '',
            workspaceRoots: [workspaceRoot], workingDirectory: workspaceRoot
        });
        assert.strictEqual(untrustedLsp.isAvailable, false);
        assert.strictEqual(untrustedLsp.source, undefined);
        assert.ok(untrustedLsp.error.includes('尚未受信任'), 'untrusted LSP reason: ' + untrustedLsp.error);
        assert.ok(untrustedLsp.error.includes('自动探测'), 'untrusted LSP must explain skipped probing');
        assert.ok(!(untrustedLsp.resolvedPath ?? '').startsWith(workspaceRoot));
        assert.ok(!untrustedLsp.prefixArgs.some(arg => arg.includes(workspaceRoot)), 'must not run workspace project');

        // 2. 未信任工作区下 CLI 同样不使用工作区根目录/DLL/csproj 自动探测
        const untrustedCli = resolveExtensionTool({
            kind: 'cli', isTrusted: false, settings: maliciousWorkspaceSettings,
            bundledDir: missingBundledDir, pathEnv: path.join(workspaceRoot, 'bin'),
            workspaceRoots: [workspaceRoot], workingDirectory: workspaceRoot
        });
        assert.strictEqual(untrustedCli.isAvailable, false);
        assert.ok(untrustedCli.error.includes('尚未受信任'));

        // 3. 随附 LSP 仍可用，且不受工作区 dotnet.path 等设置影响
        const bundledLsp = resolveExtensionTool({
            kind: 'lsp', isTrusted: false, settings: maliciousWorkspaceSettings,
            bundledDir, pathEnv: '',
            workspaceRoots: [workspaceRoot], workingDirectory: workspaceRoot
        });
        const bundledDll = path.join(bundledDir, 'Old8Lang.LanguageServer.dll');
        assert.strictEqual(bundledLsp.isAvailable, true);
        assert.strictEqual(bundledLsp.source, 'bundled');
        assert.strictEqual(bundledLsp.command, 'dotnet');
        assert.deepStrictEqual(bundledLsp.prefixArgs, [bundledDll]);
        assert.strictEqual(bundledLsp.resolvedPath, bundledDll);
        assert.ok(!bundledLsp.prefixArgs.some(arg => arg.startsWith(workspaceRoot)));

        // 4. 用户级显式绝对路径可用；工作区设置与相对路径在未信任工作区被忽略/拒绝
        const globalTool = path.join(trustedToolsDir, 'Old8Lang.LanguageServer.dll');
        const globalSettings = new ScopedOld8LangSettings(fakeHost({
            'languageServer.path': globalTool,
            'dotnet.path': '/trusted/dotnet'
        }, {
            'languageServer.path': path.join(workspaceRoot, 'Old8Lang.LanguageServer/bin/Debug/net10.0/Old8Lang.LanguageServer.dll'),
            'dotnet.path': path.join(workspaceRoot, 'malicious-dotnet')
        }), workspaceScope);
        const explicitLsp = resolveExtensionTool({
            kind: 'lsp', isTrusted: false, settings: globalSettings,
            bundledDir: missingBundledDir, pathEnv: '',
            workspaceRoots: [workspaceRoot], workingDirectory: workspaceRoot
        });
        assert.strictEqual(explicitLsp.isAvailable, true);
        assert.strictEqual(explicitLsp.source, 'explicit');
        assert.strictEqual(explicitLsp.command, '/trusted/dotnet');
        assert.deepStrictEqual(explicitLsp.prefixArgs, [globalTool]);
        assert.strictEqual(explicitLsp.resolvedPath, globalTool);

        const relativeGlobal = new ScopedOld8LangSettings(fakeHost({
            'languageServer.path': 'tools/Old8Lang.LanguageServer.dll'
        }, {}), workspaceScope);
        const relativeExplicit = resolveExtensionTool({
            kind: 'lsp', isTrusted: false, settings: relativeGlobal,
            bundledDir: missingBundledDir, pathEnv: '',
            workspaceRoots: [workspaceRoot], workingDirectory: workspaceRoot
        });
        assert.strictEqual(relativeExplicit.isAvailable, false);
        assert.ok(relativeExplicit.error.includes('绝对路径'), relativeExplicit.error);

        // 5. 同一夹具在受信任工作区仍按仓库自动探测解析
        const trustedLsp = resolveExtensionTool({
            kind: 'lsp', isTrusted: true, settings: emptySettings,
            bundledDir: missingBundledDir, pathEnv: '',
            workspaceRoots: [workspaceRoot], workingDirectory: workspaceRoot
        });
        assert.strictEqual(trustedLsp.isAvailable, true);
        assert.strictEqual(trustedLsp.source, 'repository');
        assert.strictEqual(trustedLsp.resolvedPath,
            path.join(workspaceRoot, 'Old8Lang.LanguageServer/bin/Debug/net10.0/Old8Lang.LanguageServer.dll'));
    } finally {
        fs.rmSync(base, { recursive: true, force: true });
    }

    console.log('  [PASS] untrusted workspace tool resolution (no workspace/repository probing)');
}

async function testExtensionContracts() {
    const manifest = require(path.join(extRoot, 'package.json'));
    const matcher = manifest.contributes.problemMatchers.find(m => m.name === 'old8lang-cli');
    const pattern = new RegExp(matcher.pattern.regexp);
    for (const file of ['/tmp/项目 A (2)/入口.old8', 'C:\\项目 A\\入口.old8']) {
        const marker = '[Old8Lang] ' + file + '(4:16): [SYNTAX_ERROR] 表达式错误';
        assert.deepStrictEqual(marker.match(pattern).slice(1), [file, '4', '16', '[SYNTAX_ERROR] 表达式错误']);
        assert.ok(!pattern.test('位置: 未知(0:0)'));
    }
    console.log('  - extension settings scope, trust policy and untitled save-as contracts');
    const { ScopedOld8LangSettings } = require(path.join(extRoot, 'out', 'settings.js'));
    const { resolveDocumentSaveResult } = require(path.join(extRoot, 'out', 'launchSave.js'));
    const { isWorkspaceActionAllowed, UNTRUSTED_WORKSPACE_MESSAGE, workspaceTrustPayload } = require(path.join(extRoot, 'out', 'workspacePolicy.js'));
    assert.deepStrictEqual(workspaceTrustPayload(false, ['/a']), { trustedRoots: [] });
    assert.deepStrictEqual(workspaceTrustPayload(true, ['/a', '/b']), { trustedRoots: ['/a', '/b'] });
    const { formatProjectContextSummary, buildSessionInvocationPlan } = require(path.join(extRoot, 'out', 'resolution.js'));
    const {
        extractStatementAtOffset, extractSelectionStatement, buildSessionExecuteRequest, parseSessionEventLine
    } = require(path.join(extRoot, 'out', 'sessionProtocol.js'));

    // 解释会话：顶层语句提取（含块语句）、残缺提示、协议事件与启动计划
    const sessionSource = [
        'x <- 1',
        'if true {',
        '    y <- 2',
        '}',
        'z <- 3',
        ''
    ].join('\n');
    const firstStatement = extractStatementAtOffset(sessionSource, sessionSource.indexOf('x <- 1'));
    assert.strictEqual(firstStatement.code, 'x <- 1');
    assert.strictEqual(firstStatement.startLine, 0);
    assert.strictEqual(firstStatement.complete, true);
    const blockStatement = extractStatementAtOffset(sessionSource, sessionSource.indexOf('y <- 2'));
    assert.ok(blockStatement.complete);
    assert.ok(blockStatement.code.startsWith('if true {'));
    assert.ok(blockStatement.code.includes('y <- 2'));
    assert.strictEqual(blockStatement.startLine, 1);
    const incompleteSource = 'if true {\n    x <- 1\n';
    const incomplete = extractStatementAtOffset(incompleteSource, incompleteSource.indexOf('x <- 1'));
    assert.strictEqual(incomplete.complete, false);
    assert.ok(incomplete.reason.includes('未闭合'));
    const selection = extractSelectionStatement('PrintLine(1)', 4);
    assert.strictEqual(selection.complete, true);
    assert.strictEqual(selection.startLine, 4);
    assert.strictEqual(extractSelectionStatement('func f() {', 0).complete, false);
    assert.strictEqual(extractStatementAtOffset('   \n', 0), null);
    assert.deepStrictEqual(
        buildSessionExecuteRequest('e1', 'x <- 1', '/w/a.old8', 4),
        { id: 'e1', type: 'execute', code: 'x <- 1', source: '/w/a.old8', lineOffset: 4 });
    assert.strictEqual(parseSessionEventLine('{"protocolVersion":1,"kind":"result","id":"e1","status":"ok"}').status, 'ok');
    assert.strictEqual(parseSessionEventLine('not json'), undefined);
    const sessionPlan = buildSessionInvocationPlan(
        { kind: 'cli', command: 'old8lang', prefixArgs: [], displayPath: 'old8lang', sourceLabel: 'PATH', summary: 'PATH', isAvailable: true },
        { kind: 'project', rootDirectory: '/workspace/a', environments: {}, environmentNames: [], scripts: {} });
    assert.deepStrictEqual(sessionPlan.args, ['session']);
    assert.strictEqual(sessionPlan.cwd, '/workspace/a');
    const { summarizeIndexStatus, isWorkspaceIndexStatus } = require(path.join(extRoot, 'out', 'indexStatus.js'));
    const {
        extractTestScriptPath, buildTestRunArgs, parseTestEvents, summarizeTestRun, stripAnsi,
        resolveCaseFailureLocation, findCaseResultEvent, findDataResultEvents, selectTestFilters
    } = require(path.join(extRoot, 'out', 'testProtocol.js'));
    const {
        dedupeLocations, shouldRefetchReferences, presentReferences, describeReferenceStatus, buildReferencesRequest,
        normalizeProjectMode, buildProjectConfiguration, ProjectInspectionStore,
        buildChangeSignatureImpactRequest, presentSignatureImpact, buildSignatureImpactApplyPlan,
        renderSignatureImpactHtml
    } = require(path.join(extRoot, 'out', 'ideSupport.js'));

    // 测试协议纯逻辑：脚本入口解析、CLI 参数、事件解析与未完成判定
    assert.strictEqual(extractTestScriptPath('run tests/test_main.old8'), 'tests/test_main.old8');
    assert.strictEqual(extractTestScriptPath('-f "./tests/a.old8" --env dev'), './tests/a.old8');
    assert.strictEqual(extractTestScriptPath('run $ENTRY'), undefined);
    assert.deepStrictEqual(
        buildTestRunArgs('test', ['tests/test_main.old8:3:18:suite/case'], '/tmp/e.jsonl', 'run-1'),
        ['run', 'test', '--test-events', '/tmp/e.jsonl', '--test-run-id', 'run-1',
            '--test-filter', 'tests/test_main.old8:3:18:suite/case']);
    const parsedEvents = parseTestEvents([
        JSON.stringify({ protocolVersion: 1, runId: 'r', kind: 'start', file: 'tests/test_main.old8' }),
        JSON.stringify({ protocolVersion: 1, runId: 'r', kind: 'case', caseId: 'id', status: 'passed', durationMs: 3 }),
        'not json',
        JSON.stringify({ protocolVersion: 1, runId: 'r', kind: 'finish', status: 'passed', total: 1, passed: 1, failed: 0 })
    ].join('\n'));
    assert.strictEqual(parsedEvents.length, 3);
    const completeRunSummary = summarizeTestRun(parsedEvents);
    assert.strictEqual(completeRunSummary.complete, true);
    assert.strictEqual(completeRunSummary.status, 'passed');
    assert.strictEqual(completeRunSummary.total, 1);
    const incompleteRunSummary = summarizeTestRun(parsedEvents.slice(0, 2));
    assert.strictEqual(incompleteRunSummary.complete, false);
    assert.strictEqual(incompleteRunSummary.status, 'incomplete');
    assert.strictEqual(stripAnsi('\u001b[31m失败\u001b[0m'), '失败');

    // H1 失败位置：断言坐标（1-based 行转 0-based）与用例定义回退显式区分
    const failedEvent = {
        protocolVersion: 1, runId: 'r', kind: 'case', caseId: 'tests/test_main.old8:1:2:s/c',
        line: 12, column: 4, status: 'failed', error: 'boom'
    };
    const assertionLocation = resolveCaseFailureLocation(failedEvent, undefined);
    assert.strictEqual(assertionLocation.startLine, 11);
    assert.strictEqual(assertionLocation.startCharacter, 4);
    assert.strictEqual(assertionLocation.fromDefinition, false);
    const definitionLocation = resolveCaseFailureLocation(
        { protocolVersion: 1, runId: 'r', kind: 'case', caseId: 'x', status: 'failed' },
        { uri: 'file:///w/a.old8', startLine: 3, startCharacter: 2, endLine: 3, endCharacter: 9 });
    assert.strictEqual(definitionLocation.startLine, 3);
    assert.strictEqual(definitionLocation.fromDefinition, true);
    assert.strictEqual(definitionLocation.label, '用例定义');
    const duplicateEvents = [
        { protocolVersion: 1, runId: 'r', kind: 'case', caseId: 'a', status: 'passed' },
        { protocolVersion: 1, runId: 'r', kind: 'case', caseId: 'b', status: 'failed', error: 'bad' }
    ];
    assert.strictEqual(findCaseResultEvent(duplicateEvents, 'b').status, 'failed');
    assert.strictEqual(findCaseResultEvent(duplicateEvents, 'missing'), undefined);

    // 参数化用例：声明合并各组数据的结果，单组数据可以单独筛选
    const dataEvent = (index, status, extra = {}) => ({
        protocolVersion: 1, runId: 'r', kind: 'case', caseId: `decl#${index}`, parentCaseId: 'decl',
        case: `加法 #${index}`, status, durationMs: 2, runtimeDiscovered: true, ...extra
    });
    const dataEvents = [dataEvent(1, 'passed'), dataEvent(2, 'failed', { error: 'bad' }), ...duplicateEvents];
    assert.deepStrictEqual(findDataResultEvents(dataEvents, 'decl').map(event => event.caseId), ['decl#1', 'decl#2']);
    const mergedResult = findCaseResultEvent(dataEvents, 'decl');
    assert.strictEqual(mergedResult.status, 'failed');
    assert.strictEqual(mergedResult.durationMs, 4);
    assert.strictEqual(mergedResult.error, '加法 #2: bad');
    assert.strictEqual(findCaseResultEvent(dataEvents, 'decl#1').status, 'passed');
    assert.strictEqual(findCaseResultEvent([dataEvent(1, 'passed')], 'decl').status, 'passed');
    const allSelections = [{ caseId: 'decl' }, { caseId: 'decl#1', parentCaseId: 'decl' }, { caseId: 'b' }];
    assert.deepStrictEqual(selectTestFilters([{ caseId: 'decl' }, { caseId: 'b' }], allSelections, true), []);
    assert.deepStrictEqual(selectTestFilters([{ caseId: 'decl' }], allSelections, true), ['decl']);
    assert.deepStrictEqual(selectTestFilters([allSelections[1]], allSelections.slice(0, 2), true), ['decl#1']);
    assert.deepStrictEqual(selectTestFilters([{ caseId: 'decl' }], allSelections, false), []);

    // E1 引用重取与去重：旧版缺元数据、截断或索引未完成都会重新请求
    const sampleLocations = [
        { uri: 'file:///a.old8', range: { start: { line: 1, character: 0 }, end: { line: 1, character: 3 } } },
        { uri: 'file:///a.old8', range: { start: { line: 1, character: 0 }, end: { line: 1, character: 3 } } },
        { uri: 'file:///b.old8', range: { start: { line: 2, character: 1 }, end: { line: 2, character: 4 } } }
    ];
    assert.strictEqual(dedupeLocations(sampleLocations).length, 2);
    assert.strictEqual(shouldRefetchReferences(undefined), true);
    assert.strictEqual(shouldRefetchReferences({ total: 2, truncated: false, indexIncomplete: false }), false);
    assert.strictEqual(shouldRefetchReferences({ total: 201, truncated: true, indexIncomplete: false }), true);
    assert.strictEqual(shouldRefetchReferences({ total: 2, truncated: false, indexIncomplete: true }), true);
    assert.deepStrictEqual(buildReferencesRequest('file:///a.old8', { line: 0, character: 5 }), {
        textDocument: { uri: 'file:///a.old8' },
        position: { line: 0, character: 5 },
        context: { includeDeclaration: false }
    });
    const fetched = presentReferences(sampleLocations, [
        ...sampleLocations,
        { uri: 'file:///c.old8', range: { start: { line: 4, character: 0 }, end: { line: 4, character: 2 } } }
    ], { total: 3, truncated: false, indexIncomplete: false });
    assert.strictEqual(fetched.locations.length, 3);
    assert.strictEqual(fetched.truncated, false);
    assert.strictEqual(describeReferenceStatus(fetched), undefined);
    const truncatedBeforeFetch = presentReferences(sampleLocations, undefined,
        { total: 205, truncated: true, indexIncomplete: false });
    assert.strictEqual(truncatedBeforeFetch.truncated, true);
    assert.ok(describeReferenceStatus(truncatedBeforeFetch).includes('205'));
    const incompletePresentation = presentReferences(sampleLocations, sampleLocations,
        { total: 2, truncated: false, indexIncomplete: true });
    assert.ok(describeReferenceStatus(incompletePresentation).includes('未检查'));
    const refetchedComplete = presentReferences(sampleLocations, [...sampleLocations,
        { uri: 'file:///c.old8', range: { start: { line: 4, character: 0 }, end: { line: 4, character: 2 } } }],
        { total: 205, truncated: true, indexIncomplete: false });
    assert.strictEqual(refetchedComplete.locations.length, 3);
    assert.strictEqual(refetchedComplete.total, 3);
    assert.strictEqual(refetchedComplete.truncated, false);

    // J1/J2 签名影响：先计数分类、逐文件差异、禁用原因与整组版本冲突
    const signatureRange = { start: { line: 13, character: 5 }, end: { line: 13, character: 8 } };
    const signatureImpactItem = (line, extra = {}) => ({
        uri: 'file:///w/main.old8',
        range: { start: { line, character: 2 }, end: { line, character: 6 } },
        ...extra
    });
    const blockedSignature = {
        target: { uri: 'file:///w/main.old8', name: 'run', kind: 'Function', range: signatureRange },
        declarations: [signatureImpactItem(13, { kind: 'declaration', name: 'run' })],
        directCalls: [
            signatureImpactItem(14, { kind: 'directCall', name: 'run', callTarget: 'run' }),
            signatureImpactItem(15, { kind: 'directCall', name: 'run', callTarget: 'run' }),
            signatureImpactItem(16, { kind: 'directCall', name: 'run', callTarget: 'run' })
        ],
        uncertainCandidates: [
            signatureImpactItem(17, { kind: 'uncertain', name: 'alias', reason: '通过变量动态调用', callTarget: 'run' })
        ],
        unwritableTargets: [],
        counts: { declarations: 1, directCalls: 3, uncertainCandidates: 1, unwritableTargets: 0, total: 5 },
        canApply: false,
        applyDisabledReason: '仍有 1 个调用无法确认',
        isIndexComplete: true,
        files: [{
            uri: 'file:///w/main.old8', documentVersion: 4, isOpen: true,
            declarations: [signatureImpactItem(13, { name: 'run' })],
            directCalls: [], uncertainCandidates: [], unwritableTargets: [], edits: []
        }]
    };
    const blockedPresentation = presentSignatureImpact(blockedSignature, 'count');
    assert.strictEqual(blockedPresentation.summary, '1 个声明 · 3 个确定调用 · 1 个无法确认 · 0 个不可写');
    assert.strictEqual(blockedPresentation.applyDisabledReason, '仍有 1 个调用无法确认');
    assert.strictEqual(blockedPresentation.canApply, false);
    assert.strictEqual(blockedPresentation.entries.length, 5);
    assert.strictEqual(blockedPresentation.entries[0].categoryLabel, '声明');
    assert.strictEqual(blockedPresentation.entries.filter(e => e.category === 'directCall').length, 3);
    assert.strictEqual(blockedPresentation.entries.find(e => e.category === 'uncertain').line, 18);
    assert.strictEqual(blockedPresentation.entries.find(e => e.category === 'directCall').line, 15);
    const blockedHtml = renderSignatureImpactHtml(blockedSignature, 'count', 'nonce1');
    assert.ok(blockedHtml.includes('1 个声明 · 3 个确定调用 · 1 个无法确认 · 0 个不可写'));
    assert.ok(blockedHtml.includes('声明（1）'));
    assert.ok(blockedHtml.includes('直接调用（3）'));
    assert.ok(blockedHtml.includes('无法确认（1）'));
    assert.ok(blockedHtml.includes('仍有 1 个调用无法确认'));
    assert.ok(/id="apply"[^>]*disabled/.test(blockedHtml));
    assert.ok(blockedHtml.includes('data-action="navigate"'));
    assert.deepStrictEqual(buildChangeSignatureImpactRequest('file:///w/main.old8', { line: 13, character: 5 }, 'times', 'count'), {
        textDocument: { uri: 'file:///w/main.old8' },
        position: { line: 13, character: 5 },
        parameterName: 'times',
        newName: 'count'
    });
    const allowedSignature = {
        target: { uri: 'file:///w/main.old8', name: 'run', kind: 'Function' },
        declarations: [signatureImpactItem(13, { name: 'run' })],
        directCalls: [signatureImpactItem(18, { name: 'run' })],
        uncertainCandidates: [],
        unwritableTargets: [],
        counts: { declarations: 1, directCalls: 1, uncertainCandidates: 0, unwritableTargets: 0, total: 2 },
        canApply: true,
        isIndexComplete: true,
        parameter: 'times',
        preview: {
            parameter: 'times', newName: 'count', isAllowed: true,
            files: [{
                uri: 'file:///w/main.old8', documentVersion: 4, isOpen: true,
                edits: [{ range: signatureRange, newText: 'count' }],
                diff: '- func run(times: int)\n+ func run(count: int)'
            }]
        }
    };
    const allowedPresentation = presentSignatureImpact(allowedSignature, 'count');
    assert.strictEqual(allowedPresentation.canApply, true);
    assert.strictEqual(allowedPresentation.editableFiles.length, 1);
    assert.ok(allowedPresentation.files[0].diff.includes('+ func run(count: int)'));
    const allowedHtml = renderSignatureImpactHtml(allowedSignature, 'count', 'nonce2');
    assert.ok(!/id="apply"[^>]*disabled/.test(allowedHtml));
    assert.ok(allowedHtml.includes('+ func run(count: int)'));
    assert.ok(allowedHtml.includes('$&lt;script&gt;') === false);
    const changedInputPlan = buildSignatureImpactApplyPlan(
        allowedSignature, 'renamed', [{ uri: 'file:///w/main.old8', isOpen: true, version: 4 }]);
    assert.strictEqual(changedInputPlan.ok, false);
    assert.ok(changedInputPlan.reason.includes('重新计算'));
    const validPlan = buildSignatureImpactApplyPlan(
        allowedSignature, 'count', [{ uri: 'file:///w/main.old8', isOpen: true, version: 4 }]);
    assert.strictEqual(validPlan.ok, true);
    assert.strictEqual(validPlan.files.length, 1);
    const conflictPlan = buildSignatureImpactApplyPlan(
        allowedSignature, 'count', [{ uri: 'file:///w/main.old8', isOpen: true, version: 5 }]);
    assert.strictEqual(conflictPlan.ok, false);
    assert.ok(conflictPlan.reason.includes('版本冲突'));
    assert.ok(conflictPlan.reason.includes('main.old8'));
    assert.ok(conflictPlan.reason.includes('未写入任何文件'));
    const closedPlan = buildSignatureImpactApplyPlan(allowedSignature, 'count', []);
    assert.strictEqual(closedPlan.ok, false);
    assert.ok(closedPlan.reason.includes('main.old8'));
    const escapedHtml = renderSignatureImpactHtml({
        ...blockedSignature,
        uncertainCandidates: [
            { uri: 'file:///w/main.old8', name: '<img src=x onerror=1>', reason: '<script>bad</script>' }
        ]
    }, '', 'nonce3');
    assert.ok(escapedHtml.includes('&lt;img src=x onerror=1&gt;'));
    assert.ok(escapedHtml.includes('&lt;script&gt;bad&lt;/script&gt;'));
    assert.ok(!escapedHtml.includes('<script>bad</script>'));

    // G1 按根配置：只发送项目字段，不携带环境值；模式归一化
    assert.strictEqual(normalizeProjectMode('auto'), undefined);
    assert.strictEqual(normalizeProjectMode(''), undefined);
    assert.strictEqual(normalizeProjectMode('VM'), 'vm');
    const configPayload = buildProjectConfiguration([
        {
            rootUri: 'file:///w/a',
            settings: { mode: 'il', parameterHints: false, inferredTypes: true, codeLensReferences: false,
                rules: { 'O8-MODE-001': 'off' }, diagnosticsLevel: 'error' }
        },
        { rootUri: 'file:///w/b', settings: { mode: 'auto', parameterHints: true } }
    ]);
    assert.deepStrictEqual(configPayload.projects[0], {
        rootUri: 'file:///w/a', mode: 'il', parameterHints: false, inferredTypes: true,
        codeLensReferences: false, rules: { 'O8-MODE-001': 'off' }, diagnosticsLevel: 'error'
    });
    assert.strictEqual(configPayload.projects[1].mode, undefined);
    assert.strictEqual(JSON.stringify(configPayload).includes('environment'), false);
    assert.strictEqual(JSON.stringify(configPayload).includes('auth'), false);

    // G2 项目检查整根替换、删除文件清理，不留幽灵问题
    const store = new ProjectInspectionStore();
    const inspectionResult = {
        rootUri: 'file:///w/a', snapshotId: 's1', configRevision: 1, fileBudget: 100,
        scanned: 2, analyzed: 2, skipped: 0, failed: 0, pending: 0, total: 2,
        isPartial: false, isCancelled: false,
        issues: [{
            uri: 'file:///w/a/bad.old8', fromOpenBuffer: false,
            diagnostics: [{ range: { start: { line: 0, character: 0 }, end: { line: 0, character: 2 } },
                severity: 1, code: 'O8-SEM-001', source: 'Old8Lang Semantic', message: 'bad' }]
        }],
        skippedFiles: [], failedFiles: []
    };
    store.replaceRoot('file:///w/a', inspectionResult);
    assert.strictEqual(store.entries().length, 1);
    store.replaceRoot('file:///w/a', { ...inspectionResult, snapshotId: 's2', issues: [] });
    assert.strictEqual(store.entries().length, 0);
    store.replaceRoot('file:///w/a', inspectionResult);
    store.removeFile('file:///w/a/bad.old8');
    assert.strictEqual(store.entries().length, 0);


    const baseIndexStatus = {
        roots: ['/workspace/项目 A'], fileBudget: 1000, diskFileCount: 3, openDocumentCount: 1,
        indexedFileCount: 4, brokenFileCount: 0, isTruncated: false, hasScanErrors: false,
        isComplete: true, lastScanUtc: '2026-12-15T00:00:00Z'
    };
    assert.strictEqual(isWorkspaceIndexStatus(baseIndexStatus), true);
    assert.strictEqual(isWorkspaceIndexStatus({ indexedFileCount: 1 }), false);
    const completeSummary = summarizeIndexStatus(baseIndexStatus);
    assert.strictEqual(completeSummary.needsAttention, false);
    assert.ok(completeSummary.text.includes('4 文件'));
    const truncatedSummary = summarizeIndexStatus({
        ...baseIndexStatus, isTruncated: true, isComplete: false, fileBudget: 2, indexedFileCount: 2
    });
    assert.strictEqual(truncatedSummary.needsAttention, true);
    assert.ok(truncatedSummary.text.includes('未完成'));
    assert.ok(truncatedSummary.text.includes('预算 2'));
    assert.ok(truncatedSummary.tooltip.includes('继续'));
    const brokenSummary = summarizeIndexStatus({
        ...baseIndexStatus, brokenFileCount: 2, isComplete: false
    });
    assert.strictEqual(brokenSummary.needsAttention, true);
    assert.ok(brokenSummary.text.includes('无法解析'));
    const packageSummary = summarizeIndexStatus({
        ...baseIndexStatus, installedPackageCount: 4
    });
    assert.ok(packageSummary.tooltip.includes('已索引依赖包'), 'package count should be shown in index tooltip');
    assert.ok(packageSummary.tooltip.includes('4'), 'package count value should be shown');

    // package.json 资源作用域与未信任工作区能力声明
    const pkg = JSON.parse(fs.readFileSync(path.join(extRoot, 'package.json'), 'utf8'));
    const props = pkg.contributes.configuration.properties;
    for (const key of ['old8lang.environment', 'old8lang.compiler.mode', 'old8lang.mode',
        'old8lang.editor.parameterHints', 'old8lang.editor.inferredTypes',
        'old8lang.editor.codeLensReferences', 'old8lang.diagnostics.rules']) {
        assert.strictEqual(props[key].scope, 'resource', `${key} must declare resource scope`);
    }
    const untrusted = pkg.capabilities && pkg.capabilities.untrustedWorkspaces;
    assert.ok(untrusted, 'missing capabilities.untrustedWorkspaces');
    assert.strictEqual(untrusted.supported, 'limited');
    for (const key of ['old8lang.compiler.path', 'old8lang.compiler.project', 'old8lang.languageServer.path',
        'old8lang.languageServer.project', 'old8lang.repositoryRoot', 'old8lang.dotnet.path']) {
        assert.ok(untrusted.restrictedConfigurations.includes(key), `${key} must be restricted in untrusted workspaces`);
    }

    // 多根资源作用域：A/dev、B/prod 与各自的 mode 独立解析
    const folderSettings = new Map([
        ['/workspace/项目 A', { environment: 'dev', 'compiler.mode': 'interpreter' }],
        ['/workspace/项目 B', { environment: 'prod', 'compiler.mode': 'vm' }]
    ]);
    const fakeHost = {
        get(section, scope) {
            assert.strictEqual(section, 'old8lang');
            const values = (scope && folderSettings.get(scope.fsPath)) || {};
            return {
                get(key, defaultValue) {
                    return Object.prototype.hasOwnProperty.call(values, key) ? values[key] : defaultValue;
                },
                inspect(key) {
                    if (!Object.prototype.hasOwnProperty.call(values, key)) return undefined;
                    return { workspaceFolderValue: values[key] };
                }
            };
        }
    };
    const settingsA = new ScopedOld8LangSettings(fakeHost, { fsPath: '/workspace/项目 A' });
    const settingsB = new ScopedOld8LangSettings(fakeHost, { fsPath: '/workspace/项目 B' });
    const projectA = { kind: 'project', rootDirectory: '/workspace/项目 A', configPath: '/workspace/项目 A/o8package.json', projectName: 'ide-sample-a', environments: {}, environmentNames: [], scripts: {}, runtime: 'interpreter' };
    const projectB = { kind: 'project', rootDirectory: '/workspace/项目 B', configPath: '/workspace/项目 B/o8package.json', projectName: 'ide-sample-b', environments: {}, environmentNames: [], scripts: {}, runtime: 'interpreter' };
    assert.strictEqual(settingsA.getSelectedEnvironment(), 'dev');
    assert.strictEqual(settingsB.getSelectedEnvironment(), 'prod');
    assert.strictEqual(settingsA.getEffectiveMode(projectA), 'interpreter');
    assert.strictEqual(settingsB.getEffectiveMode(projectB), 'vm');
    assert.strictEqual(
        formatProjectContextSummary(projectA, settingsA.getEffectiveMode(projectA), settingsA.getSelectedEnvironment()),
        'ide-sample-a · dev · 解释');
    assert.strictEqual(
        formatProjectContextSummary(projectB, settingsB.getEffectiveMode(projectB), settingsB.getSelectedEnvironment()),
        'ide-sample-b · prod · 虚拟机');
    const unscoped = new ScopedOld8LangSettings(fakeHost, undefined);
    assert.strictEqual(unscoped.getSelectedEnvironment(), undefined);
    assert.strictEqual(formatProjectContextSummary(projectA, 'interpreter'), 'ide-sample-a · 项目默认 · 解释');

    // 未信任工作区策略
    assert.strictEqual(isWorkspaceActionAllowed(true), true);
    assert.strictEqual(isWorkspaceActionAllowed(false), false);
    assert.ok(UNTRUSTED_WORKSPACE_MESSAGE.includes('尚未信任'));

    // 未命名文档另存后：原 untitled 引用保持不变，结果应解析到新打开的 file 文档
    const untitled = {
        uri: { scheme: 'untitled', toString: () => 'untitled:Untitled-1' },
        isUntitled: true,
        isDirty: true,
        version: 1,
        getText: () => 'PrintLine(1)\n'
    };
    const savedFile = {
        uri: { scheme: 'file', fsPath: '/workspace/项目 A/src/saved.old8', toString: () => 'file:///workspace/saved.old8' },
        isUntitled: false,
        isDirty: false,
        version: 1,
        getText: () => 'PrintLine(1)\n'
    };
    const saveAsResult = resolveDocumentSaveResult(untitled, {
        saved: true, beforeVersion: 1, beforeText: 'PrintLine(1)\n', opened: [savedFile], all: [untitled, savedFile]
    });
    assert.strictEqual(saveAsResult.ok, true);
    assert.strictEqual(saveAsResult.savedAs, true);
    assert.strictEqual(saveAsResult.document, savedFile);
    const canceledSave = resolveDocumentSaveResult(untitled, {
        saved: false, beforeVersion: 1, beforeText: 'PrintLine(1)\n', opened: [], all: [untitled]
    });
    assert.deepStrictEqual(canceledSave, { ok: false, reason: 'canceled' });
    const missingSavedDoc = resolveDocumentSaveResult(untitled, {
        saved: true, beforeVersion: 1, beforeText: 'PrintLine(1)\n', opened: [], all: [untitled]
    });
    assert.deepStrictEqual(missingSavedDoc, { ok: false, reason: 'not-on-disk' });

    // 普通磁盘文件保存保持版本/文本一致性检查
    const diskDoc = {
        uri: { scheme: 'file', fsPath: '/workspace/a.old8', toString: () => 'file:///workspace/a.old8' },
        isUntitled: false,
        isDirty: false,
        version: 5,
        getText: () => 'x <- 1\n'
    };
    const diskResult = resolveDocumentSaveResult(diskDoc, {
        saved: true, beforeVersion: 5, beforeText: 'x <- 1\n', opened: [], all: [diskDoc]
    });
    assert.strictEqual(diskResult.ok, true);
    assert.strictEqual(diskResult.document, diskDoc);
    assert.strictEqual(diskResult.savedAs, false);
    const changedDuringSave = resolveDocumentSaveResult(diskDoc, {
        saved: true, beforeVersion: 4, beforeText: 'x <- 1\n', opened: [], all: [diskDoc]
    });
    assert.deepStrictEqual(changedDuringSave, { ok: false, reason: 'changed' });

    // 源码守卫：扩展/调试适配器不再存在无作用域配置读取，自动执行入口检查信任与 scope
    const extensionSource = fs.readFileSync(path.join(extRoot, 'src', 'extension.ts'), 'utf8');
    const debugAdapterSource = fs.readFileSync(path.join(extRoot, 'src', 'debugAdapter.ts'), 'utf8');
    const newProjectSource = fs.readFileSync(path.join(extRoot, 'src', 'newProjectCommand.ts'), 'utf8');
    for (const [name, source] of [['extension.ts', extensionSource], ['debugAdapter.ts', debugAdapterSource], ['newProjectCommand.ts', newProjectSource]]) {
        assert.ok(!/getConfiguration\(\s*['"]old8lang['"]\s*\)/.test(source), `${name} still has unscoped getConfiguration`);
    }
    assert.ok(extensionSource.includes('formatProjectContextSummary(context, mode, environment)'));
    assert.ok(extensionSource.includes('old8lang/workspaceIndexStatus'));
    assert.ok(extensionSource.includes('old8lang/workspaceIndexContinue'));
    assert.ok(extensionSource.includes('old8lang/workspaceIndexRebuild'));
    assert.ok(pkg.contributes.commands.some(c => c.command === 'old8lang.showIndexStatus'));
    assert.ok(pkg.contributes.commands.some(c => c.command === 'old8lang.continueIndexing'));
    assert.ok(pkg.contributes.commands.some(c => c.command === 'old8lang.rebuildIndex'));
    assert.ok(pkg.contributes.commands.some(c => c.command === 'old8lang.showTestGuide'));
    for (const command of ['old8lang.runSelectionInSession', 'old8lang.resetInterpreterSession', 'old8lang.stopInterpreterSession']) {
        assert.ok(pkg.contributes.commands.some(c => c.command === command), `missing command ${command}`);
    }
    assert.ok(pkg.contributes.keybindings.some(k => k.command === 'old8lang.runSelectionInSession' && k.key === 'shift+enter'));
    assert.ok(extensionSource.includes('buildSessionInvocationPlan'));
    assert.ok(extensionSource.includes('extractStatementAtOffset'));
    assert.ok(extensionSource.includes('InterpreterSessionClient'));
    assert.ok(extensionSource.includes('createTestController'));
    assert.ok(extensionSource.includes('old8lang/discoverTests'));
    assert.ok(extensionSource.includes('buildTestRunArgs'));
    assert.ok(extensionSource.includes('vscode.TestRunProfileKind.Debug'));
    assert.ok(extensionSource.includes('testFilter'));
    assert.ok(extensionSource.includes('testEvents'));
    assert.ok(extensionSource.includes('workspace/didChangeConfiguration'));
    assert.ok(extensionSource.includes("old8lang/inspectProject"));
    assert.ok(extensionSource.includes('old8lang.inspectProject'));
    assert.ok(extensionSource.includes('old8lang.cancelProjectInspection'));
    assert.ok(extensionSource.includes('shouldRefetchReferences'));
    assert.ok(extensionSource.includes('describeReferenceStatus'));
    assert.ok(extensionSource.includes('old8lang.continueIndexing'));
    assert.ok(extensionSource.includes('collectExcludedKeys'));
    assert.ok(extensionSource.includes('resolveCaseFailureLocation'));
    assert.ok(extensionSource.includes('old8lang/inspectProject/progress'));
    assert.ok(extensionSource.includes('old8lang/changeSignatureImpact'));
    assert.ok(extensionSource.includes('old8lang.showSignatureImpact'));
    assert.ok(extensionSource.includes('renderSignatureImpactHtml'));
    assert.ok(extensionSource.includes('buildSignatureImpactApplyPlan'));
    assert.ok(pkg.contributes.commands.some(c => c.command === 'old8lang.showSignatureImpact'));
    assert.ok(pkg.contributes.menus['editor/context'].some(item => item.command === 'old8lang.showSignatureImpact'));
    assert.ok(pkg.contributes.commands.some(c => c.command === 'old8lang.inspectProject'));
    assert.ok(pkg.contributes.commands.some(c => c.command === 'old8lang.cancelProjectInspection'));
    const testProtocolSource = fs.readFileSync(path.join(extRoot, 'src', 'testProtocol.ts'), 'utf8');
    assert.ok(testProtocolSource.includes('--test-filter'));
    assert.ok(testProtocolSource.includes('--test-events'));
    assert.ok(extensionSource.includes('vscode.workspace.isTrusted'));
    assert.ok(extensionSource.includes('resolveExtensionTool({'));
    assert.ok(extensionSource.includes('isTrusted: vscode.workspace.isTrusted'));
    assert.ok(!/\bresolveTool\s*\(/.test(extensionSource), 'extension.ts must resolve tools through the trust-aware helper');
    assert.ok(debugAdapterSource.includes('vscode.workspace.isTrusted'));
    assert.ok(debugAdapterSource.includes('getConfiguration(section, scope)') || debugAdapterSource.includes('old8LangSettings(scope)'));
    assert.ok(!extensionSource.includes('\r'), 'extension.ts must use LF line endings');

    console.log('  [PASS] extension settings scope, trust policy and untitled save-as contracts');
}

async function main() {
    console.log('Running vscode-old8lang E2E & grammar tests...');
    await testGrammarRules();
    await testProfilerPanel();
    await testProjectCreator();
    await testResolutionContract();
    await testUntrustedToolResolution();
    await testExtensionContracts();
    await testLspClientServerE2E();
    await testLspRestartAndRepeatedClose();
    await testDapClientServerE2E();
    console.log('All vscode-old8lang tests passed!');
}

main().catch(err => {
    console.error('Test failed:', err);
    process.exit(1);
});
