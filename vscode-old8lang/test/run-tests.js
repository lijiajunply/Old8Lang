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
        '    public func speak() -> string {',
        '        return this.name',
        '    }',
        '}',
        'class Dog extends Animal {',
        '    public func bark() -> string {',
        '        return this.speak()',
        '    }',
        '}',
        'func run(times: int) -> string {',
        '    dog <- Dog()',
        '    out <- dog.bark()',
        '    return out',
        '}',
        'res <- run(1)',
        ''
    ].join('\n');
    fs.writeFileSync(mainPath, source, 'utf8');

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
            'func mul(x: int, y: int) -> int {',  // 1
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

async function main() {
    console.log('Running vscode-old8lang E2E & grammar tests...');
    await testGrammarRules();
    await testProfilerPanel();
    await testProjectCreator();
    await testLspClientServerE2E();
    await testLspRestartAndRepeatedClose();
    await testDapClientServerE2E();
    console.log('All vscode-old8lang tests passed!');
}

main().catch(err => {
    console.error('Test failed:', err);
    process.exit(1);
});
