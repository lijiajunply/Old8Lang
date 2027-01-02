/* Old8Lang GuiWebProtocol v1 DOM renderer. All text is set through textContent. */
(function (global) {
  'use strict';

  function createRenderer(container, send, options) {
    var singleWindow = !!(options && options.singleWindow);
    var windows = Object.create(null);
    var order = [];
    var activeWindowId = null;
    var tabBar = null;
    var errorBar = null;

    function create(tag, className) {
      var el = document.createElement(tag);
      if (className) el.className = className;
      return el;
    }

    function ensureChrome() {
      if (!errorBar) {
        errorBar = create('div', 'o8-errors');
      }
      if (!singleWindow && !tabBar) {
        tabBar = create('div', 'o8-window-tabs');
      }
      if (tabBar && tabBar.parentNode !== container) {
        container.insertBefore(tabBar, container.firstChild);
      }
      if (errorBar.parentNode !== container) {
        container.insertBefore(errorBar, singleWindow ? container.firstChild : tabBar.nextSibling);
      }
    }

    function getWindow(windowId, title) {
      var win = windows[windowId];
      if (win) return win;
      ensureChrome();
      var panel;
      var header = null;
      var titleEl = null;
      var tab = null;
      var body;
      if (singleWindow) {
        panel = create('div');
        panel.dataset.windowId = windowId;
        body = panel;
      } else {
        panel = create('section', 'o8-window');
        panel.dataset.windowId = windowId;
        header = create('header', 'o8-window-header');
        titleEl = create('span', 'o8-window-title');
        var close = create('button', 'o8-window-close');
        close.type = 'button';
        close.textContent = '×';
        close.title = '关闭窗口';
        close.addEventListener('click', function () {
          sendSafe({ type: 'windowClosed', windowId: windowId });
          removeWindow(windowId);
        });
        header.appendChild(titleEl);
        header.appendChild(close);
        tab = create('button', 'o8-window-tab');
        tab.type = 'button';
        tab.addEventListener('click', function () { selectWindow(windowId); });
        tabBar.appendChild(tab);
      }
      if (!singleWindow) {
        body = create('div', 'o8-window-body');
        panel.appendChild(header);
        panel.appendChild(body);
      }
      container.appendChild(panel);
      win = {
        id: windowId,
        panel: panel,
        tab: tab,
        titleEl: titleEl,
        body: body,
        elements: Object.create(null),
        title: title || ''
      };
      windows[windowId] = win;
      order.push(windowId);
      activeWindowId = windowId;
      updateTabs();
      return win;
    }

    function sendSafe(frame) {
      if (typeof send === 'function') send(frame);
    }

    function selectWindow(windowId) {
      if (!windows[windowId]) return;
      activeWindowId = windowId;
      updateTabs();
    }

    function removeWindow(windowId) {
      var win = windows[windowId];
      if (!win) return;
      if (win.panel.parentNode) win.panel.parentNode.removeChild(win.panel);
      if (win.tab && win.tab.parentNode) win.tab.parentNode.removeChild(win.tab);
      delete windows[windowId];
      order = order.filter(function (id) { return id !== windowId; });
      if (activeWindowId === windowId) activeWindowId = order.length ? order[order.length - 1] : null;
      updateTabs();
    }

    function updateTabs() {
      order.forEach(function (id) {
        var win = windows[id];
        var active = id === activeWindowId;
        var label = win.title || id;
        if (singleWindow) {
          win.panel.hidden = !active;
        } else {
          win.panel.classList.toggle('o8-window-active', active);
        }
        if (win.titleEl) win.titleEl.textContent = label;
        if (win.tab) {
          win.tab.textContent = label;
          win.tab.classList.toggle('o8-window-tab-active', active);
        }
      });
      if (tabBar) tabBar.hidden = order.length === 0;
    }

    function sameKind(el, node) {
      return !!el && el.dataset && el.dataset.nodeId === node.nodeId && el.dataset.kind === node.kind;
    }

    function isFiniteNumber(value) {
      return typeof value === 'number' && Number.isFinite(value);
    }

    function mark(el, node) {
      el.dataset.nodeId = node.nodeId;
      el.dataset.kind = node.kind;
      return el;
    }

    function renderNode(node, oldEl, win, newMap) {
      var el = oldEl;
      if (!sameKind(el, node)) {
        var tag = 'div';
        if (node.kind === 'button') tag = 'button';
        else if (node.kind === 'textField' || node.kind === 'slider') tag = 'input';
        else if (node.kind === 'checkbox') tag = 'label';
        else if (node.kind === 'select') tag = 'select';
        else if (node.kind === 'text') tag = 'span';
        el = mark(create(tag), node);
        initElement(el, node, win);
      }
      newMap[node.nodeId] = el;
      updateElement(el, node, win, newMap);
      return el;
    }

    function initElement(el, node, win) {
      if (node.kind === 'button') {
        el.type = 'button';
        el.className = 'o8-btn';
        el.addEventListener('click', function () {
          sendSafe({ type: 'click', windowId: win.id, nodeId: node.nodeId });
        });
      } else if (node.kind === 'vstack') {
        el.className = 'o8-vstack';
      } else if (node.kind === 'hstack') {
        el.className = 'o8-hstack';
      } else if (node.kind === 'padding') {
        el.className = 'o8-pad';
      } else if (node.kind === 'scroll') {
        el.className = 'o8-scroll';
      } else if (node.kind === 'table') {
        el.className = 'o8-table-wrap';
      } else if (node.kind === 'text') {
        el.className = 'o8-text';
      } else if (node.kind === 'textField') {
        el.type = 'text';
        el.className = 'o8-input';
        el.addEventListener('compositionstart', function () { el.dataset.composing = '1'; });
        el.addEventListener('compositionend', function () {
          delete el.dataset.composing;
          delete el.dataset.pendingValue;
          sendSafe({ type: 'change', windowId: win.id, nodeId: node.nodeId, value: el.value });
        });
        el.addEventListener('input', function () {
          if (el.dataset.composing === '1') return;
          delete el.dataset.pendingValue;
          sendSafe({ type: 'change', windowId: win.id, nodeId: node.nodeId, value: el.value });
        });
        el.addEventListener('blur', function () {
          delete el.dataset.composing;
          if (typeof el.dataset.pendingValue === 'string') {
            el.value = el.dataset.pendingValue;
            delete el.dataset.pendingValue;
          }
        });
      } else if (node.kind === 'checkbox') {
        el.className = 'o8-check';
        var box = document.createElement('input');
        box.type = 'checkbox';
        var label = document.createElement('span');
        label.className = 'o8-check-label';
        el.appendChild(box);
        el.appendChild(label);
        box.addEventListener('change', function () {
          sendSafe({ type: 'change', windowId: win.id, nodeId: node.nodeId, value: box.checked });
        });
      } else if (node.kind === 'select') {
        el.className = 'o8-select';
        el.addEventListener('change', function () {
          if (el.selectedIndex < 0) return;
          sendSafe({ type: 'change', windowId: win.id, nodeId: node.nodeId, value: el.value });
        });
      } else if (node.kind === 'slider') {
        el.type = 'range';
        el.className = 'o8-slider';
        el.setAttribute('step', 'any');
        el.addEventListener('input', function () {
          var value = Number(el.value);
          if (Number.isFinite(value)) {
            sendSafe({ type: 'change', windowId: win.id, nodeId: node.nodeId, value: value });
          }
        });
      }
    }

    function updateElement(el, node, win, newMap) {
      if (node.kind === 'text') {
        el.textContent = node.text == null ? '' : String(node.text);
        el.style.fontSize = isFiniteNumber(node.fontSize) ? String(node.fontSize) + 'px' : '';
      } else if (node.kind === 'button') {
        el.textContent = node.label == null ? '' : String(node.label);
        el.classList.toggle('o8-busy', node.busy === true);
        if (node.busy === true) el.setAttribute('aria-busy', 'true');
        else el.removeAttribute('aria-busy');
      } else if (node.kind === 'vstack' || node.kind === 'hstack') {
        el.style.gap = isFiniteNumber(node.spacing) ? String(node.spacing) + 'px' : '';
        var wanted = (node.children || []).map(function (child) {
          return renderNode(child, win.elements[child.nodeId], win, newMap);
        });
        wanted.forEach(function (childEl, index) {
          if (el.children[index] !== childEl) el.insertBefore(childEl, el.children[index] || null);
        });
        while (el.children.length > wanted.length) el.removeChild(el.lastChild);
      } else if (node.kind === 'padding' || node.kind === 'scroll') {
        if (node.kind === 'padding') {
          el.style.padding = isFiniteNumber(node.padding) ? String(node.padding) + 'px' : '';
        }
        if (node.child) {
          var childEl = renderNode(node.child, win.elements[node.child.nodeId], win, newMap);
          if (el.firstChild !== childEl) {
            while (el.firstChild) el.removeChild(el.firstChild);
            el.appendChild(childEl);
          }
        } else if (el.firstChild) {
          el.removeChild(el.firstChild);
        }
      } else if (node.kind === 'textField') {
        el.placeholder = node.placeholder == null ? '' : String(node.placeholder);
        var external = node.value == null ? '' : String(node.value);
        if (document.activeElement === el) {
          if (el.dataset.composing === '1') {
            el.dataset.pendingValue = external;
          } else if (el.value === external) {
            delete el.dataset.pendingValue;
          } else {
            el.dataset.pendingValue = external;
          }
        } else {
          delete el.dataset.pendingValue;
          if (el.value !== external) el.value = external;
        }
      } else if (node.kind === 'checkbox') {
        var box = el.firstChild;
        var label = el.lastChild;
        var checked = node.checked === true;
        if (box.checked !== checked) box.checked = checked;
        if (label.textContent !== (node.label == null ? '' : String(node.label))) {
          label.textContent = node.label == null ? '' : String(node.label);
        }
      } else if (node.kind === 'select') {
        var signature = JSON.stringify(node.options || []);
        if (el.dataset.optionsSignature !== signature) {
          while (el.firstChild) el.removeChild(el.firstChild);
          (node.options || []).forEach(function (option) {
            var opt = document.createElement('option');
            opt.value = String(option);
            opt.textContent = String(option);
            el.appendChild(opt);
          });
          el.dataset.optionsSignature = signature;
        }
        var options = node.options || [];
        el.selectedIndex = node.value == null ? -1 : options.indexOf(String(node.value));
      } else if (node.kind === 'slider') {
        var min = Number(node.min != null ? node.min : 0);
        var max = Number(node.max != null ? node.max : 1);
        if (!Number.isFinite(min)) min = 0;
        if (!Number.isFinite(max) || max < min) max = min;
        el.min = String(min);
        el.max = String(max);
        var serverValue = Number(node.numberValue != null ? node.numberValue : min);
        if (!Number.isFinite(serverValue)) serverValue = min;
        el.dataset.serverValue = String(serverValue);
        var clamped = Math.min(max, Math.max(min, serverValue));
        if (el.value !== String(clamped)) el.value = String(clamped);
      } else if (node.kind === 'table') {
        while (el.firstChild) el.removeChild(el.firstChild);
        var table = document.createElement('table');
        table.className = 'o8-table';
        var thead = document.createElement('thead');
        var headRow = document.createElement('tr');
        (node.columns || []).forEach(function (column) {
          var th = document.createElement('th');
          th.textContent = String(column);
          headRow.appendChild(th);
        });
        thead.appendChild(headRow);
        var tbody = document.createElement('tbody');
        (node.rows || []).forEach(function (row) {
          var tr = document.createElement('tr');
          (row || []).forEach(function (cell) {
            var td = document.createElement('td');
            td.textContent = cell == null ? '' : String(cell);
            tr.appendChild(td);
          });
          tbody.appendChild(tr);
        });
        table.appendChild(thead);
        table.appendChild(tbody);
        el.appendChild(table);
      }
    }

    function applyRoot(win, rootNode) {
      var nextMap = Object.create(null);
      var rootEl = renderNode(rootNode, win.elements[rootNode.nodeId], win, nextMap);
      win.elements = nextMap;
      return rootEl;
    }

    function apply(frame) {
      if (!frame || !frame.type) return;
      ensureChrome();
      if (frame.type === 'mount') {
        var win = getWindow(frame.windowId, frame.title);
        win.title = frame.title || '';
        if (frame.root) {
          var rootEl = applyRoot(win, frame.root);
          win.body.replaceChildren(rootEl);
        } else {
          win.elements = Object.create(null);
          win.body.replaceChildren();
        }
        selectWindow(frame.windowId);
      } else if (frame.type === 'update') {
        var winUpdate = windows[frame.windowId];
        if (!winUpdate || !frame.root) return;
        var updated = applyRoot(winUpdate, frame.root);
        if (winUpdate.body.firstChild !== updated) winUpdate.body.replaceChildren(updated);
      } else if (frame.type === 'busy') {
        var winBusy = windows[frame.windowId];
        if (!winBusy) return;
        var target = winBusy.elements[frame.nodeId];
        if (!target) return;
        target.classList.toggle('o8-busy', frame.busy === true);
        if (frame.busy === true) target.setAttribute('aria-busy', 'true');
        else target.removeAttribute('aria-busy');
      } else if (frame.type === 'close') {
        removeWindow(frame.windowId);
      } else if (frame.type === 'error') {
        var banner = create('div', 'o8-error');
        banner.textContent = String(frame.message || '错误');
        errorBar.appendChild(banner);
      }
    }

    return {
      apply: apply,
      windowsCount: function () { return order.length; },
      hasErrors: function () { return !!errorBar && errorBar.childNodes.length > 0; }
    };
  }

  function autoStart() {
    if (global.__O8_GUI_NO_AUTO__) return;
    if (typeof document === 'undefined' || !document.getElementById) return;
    var root = document.getElementById('o8-root');
    if (!root) return;
    if (location.protocol !== 'http:' && location.protocol !== 'https:') return;
    if (location.search && location.search.indexOf('token=') >= 0 && global.history && global.history.replaceState) {
      global.history.replaceState(null, '', '/');
    }
    var url = (location.protocol === 'https:' ? 'wss://' : 'ws://') + location.host + '/ws';
    var socket = new WebSocket(url);
    var renderer = createRenderer(root, function (frame) {
      if (socket.readyState === 1) socket.send(JSON.stringify(frame));
    }, { singleWindow: root.dataset.singleWindow === 'true' });
    socket.addEventListener('message', function (event) {
      try { renderer.apply(JSON.parse(event.data)); } catch (err) { /* ignore malformed frame */ }
    });
  }

  global.O8GuiDom = { createRenderer: createRenderer, autoStart: autoStart };
  if (typeof document !== 'undefined' && document.readyState === 'loading') {
    document.addEventListener('DOMContentLoaded', autoStart);
  } else {
    autoStart();
  }
})(typeof window !== 'undefined' ? window : globalThis);
