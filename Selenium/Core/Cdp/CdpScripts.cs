// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

namespace Selenium.Core.Cdp {

    /// <summary>
    /// Functions run in the page with Runtime.callFunctionOn. `this` is the
    /// element (or the document) the command applies to. Errors are thrown as
    /// "WD:&lt;status&gt;:&lt;message&gt;" so that the server can answer with the JSON Wire
    /// status chromedriver would have answered.
    /// </summary>
    static class CdpScripts {

        /// <summary>
        /// function(strategy, value, all): the element(s) under `this` that match.
        /// Returns an element, null, or an array of elements.
        /// </summary>
        public const string FIND = @"function(strategy, value, all) {
  var root = this, doc = root.ownerDocument || root;
  if (root.nodeType === 1 && !root.isConnected)
    throw new Error('WD:10:stale element reference: element is not attached to the page document');
  function invalid(msg) { return new Error('WD:32:invalid selector: ' + msg); }
  function css(selector) {
    try {
      return all ? Array.prototype.slice.call(root.querySelectorAll(selector)) : root.querySelector(selector);
    } catch (e) {
      throw invalid('An invalid or illegal selector was specified');
    }
  }
  function visibleText(e) {
    return (e.innerText || '').replace(/ /g, ' ').replace(/^[ \t\r\n]+|[ \t\r\n]+$/g, '');
  }
  function links(match) {
    var found = [], anchors = root.querySelectorAll('a');
    for (var i = 0; i < anchors.length; i++) {
      if (match(visibleText(anchors[i]))) {
        if (!all) return anchors[i];
        found.push(anchors[i]);
      }
    }
    return all ? found : null;
  }
  switch (strategy) {
    case 'id':
      return css('#' + CSS.escape(value));
    case 'name':
      return css('[name=""' + CSS.escape(value) + '""]');
    case 'class name':
      if (/\s/.test(value.replace(/^\s+|\s+$/g, '')))
        throw invalid('Compound class names not permitted');
      return css('.' + CSS.escape(value.replace(/^\s+|\s+$/g, '')));
    case 'css selector':
      return css(value);
    case 'tag name':
      var tags = root.getElementsByTagName(value);
      return all ? Array.prototype.slice.call(tags) : (tags[0] || null);
    case 'link text':
      return links(function(t) { return t === value; });
    case 'partial link text':
      return links(function(t) { return t.indexOf(value) !== -1; });
    case 'xpath':
      var snapshot;
      try {
        snapshot = doc.evaluate(value, root, null, 7 /* ORDERED_NODE_SNAPSHOT_TYPE */, null);
      } catch (e) {
        throw invalid('Unable to locate an element with the xpath expression ' + value +
          ' because of the following error:\n' + e.message);
      }
      var nodes = [];
      for (var j = 0; j < snapshot.snapshotLength; j++) {
        var node = snapshot.snapshotItem(j);
        if (node.nodeType !== 1)
          throw invalid('The result of the xpath expression ""' + value + '"" is: ' + node +
            '. It should be an element.');
        if (!all) return node;
        nodes.push(node);
      }
      return all ? nodes : null;
  }
  throw new Error('WD:32:invalid selector: Unknown locator strategy ' + strategy);
}";

        /// <summary>Throws the stale-element error when `this` left the document.</summary>
        const string CHECK_ATTACHED = @"
  if (!this.isConnected)
    throw new Error('WD:10:stale element reference: element is not attached to the page document');";

        /// <summary>
        /// function(): the visible text of the element, as the WebDriver atom
        /// getVisibleText gives it. TODO(truth): white-space other than normal
        /// and pre inside a larger element.
        /// </summary>
        public const string TEXT = @"function() {" + CHECK_ATTACHED + @"
  var e = this;
  var tag = e.tagName.toUpperCase();
  var select = (tag === 'OPTION' || tag === 'OPTGROUP') ? e.closest('select') : null;
  var shown = select || e;   // an option is shown when its select is
  if (!(" + SHOWN + @")(shown))
    return '';
  if (select)   // options have no layout box of their own: innerText would be empty
    return (e.textContent || '').replace(/[ \t\r\n ]+/g, ' ').replace(/^ | $/g, '');
  var text = (e.innerText || '').replace(/ /g, ' ');
  // Preformatted text keeps the spaces at its line ends (2.0.9.0 with
  // chromedriver 2.21 and 158 give 'pre   kept\n  line2  ').
  if (/^(pre|pre-wrap|break-spaces)$/.test(e.ownerDocument.defaultView.getComputedStyle(e).whiteSpace))
    return text;
  var lines = text.split('\n');
  for (var i = 0; i < lines.length; i++)
    lines[i] = lines[i].replace(/^[ \t\r]+|[ \t\r]+$/g, '');
  return lines.join('\n').replace(/^\n+|\n+$/g, '');
}";

        /// <summary>
        /// function(): scrolls the element into view when it is not fully
        /// visible. Returns 'option' for an OPTION of a SELECT, which is not
        /// clicked with the mouse but selected (see SELECT_OPTION).
        /// </summary>
        public const string SCROLL_INTO_VIEW = @"function() {" + CHECK_ATTACHED + @"
  if (this.tagName === 'OPTION' && this.closest('select'))
    return 'option';
  var r = this.getBoundingClientRect();
  var w = window.innerWidth || document.documentElement.clientWidth;
  var h = window.innerHeight || document.documentElement.clientHeight;
  if (r.top < 0 || r.left < 0 || r.bottom > h || r.right > w)
    this.scrollIntoView({ block: 'end', inline: 'nearest' });
}";

        /// <summary>
        /// function(x, y): null when a click at (x, y) reaches the element,
        /// otherwise the outer HTML start tag of the element that would get it.
        /// </summary>
        public const string HIT_TEST = @"function(x, y) {" + CHECK_ATTACHED + @"
  // (x, y) is in the top-level viewport; inside a frame, move it into the frame's own.
  var w = this.ownerDocument.defaultView;
  try {
    while (w && w.frameElement) {
      var fe = w.frameElement, fr = fe.getBoundingClientRect(), cs = w.parent.getComputedStyle(fe);
      x -= fr.left + fe.clientLeft + parseFloat(cs.paddingLeft || '0');
      y -= fr.top + fe.clientTop + parseFloat(cs.paddingTop || '0');
      w = w.parent;
    }
  } catch (e) { }
  var hit = this.ownerDocument.elementFromPoint(x, y);
  if (!hit || hit === this || this.contains(hit))
    return null;
  for (var p = hit; p; p = p.parentElement)   // a label of the element, an option of a select...
    if (p === this) return null;
  var html = hit.outerHTML || String(hit);
  var close = html.indexOf('>');
  return close > 0 ? html.substring(0, close + 1) : html;
}";

        /// <summary>
        /// function(): gives the focus to the element and puts the caret at the
        /// end of its text, as chromedriver does before typing. Returns the
        /// input type for an INPUT element, or ''.
        /// </summary>
        public const string FOCUS = @"function() {" + CHECK_ATTACHED + @"
  var e = this;
  if (document.activeElement !== e) {
    if (document.activeElement && document.activeElement.blur && document.activeElement !== document.body)
      document.activeElement.blur();
    e.focus();
  }
  var type = e.tagName === 'INPUT' ? (e.type || 'text').toLowerCase() : '';
  if (e.tagName === 'TEXTAREA' || /^(text|search|url|tel|password)$/.test(type)) {
    try { var n = e.value.length; e.setSelectionRange(n, n); } catch (x) { }
  } else if (e.isContentEditable) {
    var sel = window.getSelection(), range = document.createRange();
    range.selectNodeContents(e);
    range.collapse(false);
    sel.removeAllRanges();
    sel.addRange(range);
  }
  return type;
}";

        /// <summary>function(): empties an editable element, as the WebDriver atom clear does.</summary>
        public const string CLEAR = @"function() {" + CHECK_ATTACHED + @"
  var e = this;
  if (e.disabled || e.readOnly)
    throw new Error('WD:12:invalid element state: Element must be user-editable in order to clear it.');
  if (e.isContentEditable) {
    e.innerHTML = '';
  } else if ('value' in e) {
    if (e.value === '') return;
    e.focus();
    e.value = '';
    e.dispatchEvent(new Event('input', { bubbles: true }));
    e.dispatchEvent(new Event('change', { bubbles: true }));
  } else {
    throw new Error('WD:12:invalid element state: Element must be user-editable in order to clear it.');
  }
}";

        /// <summary>function(name): the attribute or property, as the WebDriver atom getAttribute gives it.</summary>
        public const string GET_ATTRIBUTE = @"function(name) {" + CHECK_ATTACHED + @"
  var e = this, lower = name.toLowerCase();
  var booleans = /^(async|autofocus|autoplay|checked|compact|complete|controls|declare|defaultchecked|defaultselected|defer|disabled|draggable|ended|formnovalidate|hidden|indeterminate|iscontenteditable|ismap|itemscope|loop|multiple|muted|nohref|noresize|noshade|novalidate|nowrap|open|paused|pubdate|readonly|required|reversed|scoped|seamless|seeking|selected|spellcheck|truespeed|willvalidate)$/;
  if (lower === 'style')
    return e.style.cssText;
  if ((lower === 'selected' || lower === 'checked') && ('checked' in e || 'selected' in e))
    return (e.checked || e.selected) ? 'true' : null;
  if (lower === 'class') lower = 'className';
  var prop = e[lower === 'className' ? 'className' : name];
  if (booleans.test(lower))
    return (prop === true || e.hasAttribute(name)) ? 'true' : null;
  if (prop !== undefined && prop !== null && typeof prop !== 'object' && typeof prop !== 'function')
    return String(prop);
  var attr = e.getAttribute(name);
  return attr === null ? null : attr;
}";

        /// <summary>function(): lower-case tag name.</summary>
        public const string TAG_NAME = @"function() {" + CHECK_ATTACHED + @"
  return this.tagName.toLowerCase();
}";

        /// <summary>
        /// function(): selects an OPTION as the WebDriver atom setSelected does
        /// for a click on it: a single select keeps a selected option, a
        /// multiple select toggles it; input and change are fired on the SELECT.
        /// </summary>
        public const string SELECT_OPTION = @"function() {" + CHECK_ATTACHED + @"
  var select = this.closest('select');
  if (this.disabled || select.disabled || (this.parentElement && this.parentElement.tagName === 'OPTGROUP' && this.parentElement.disabled))
    throw new Error('WD:12:invalid element state: You may not select a disabled option');
  if (select.multiple) {
    this.selected = !this.selected;
  } else {
    if (this.selected) return;
    this.selected = true;
  }
  select.dispatchEvent(new Event('input', { bubbles: true }));
  select.dispatchEvent(new Event('change', { bubbles: true }));
}";

        /// <summary>
        /// function(): whether the element would be seen by a user.
        /// </summary>
        public const string IS_DISPLAYED = @"function() {" + CHECK_ATTACHED + @"
  return (" + SHOWN + @")(this);
}";

        /// <summary>
        /// A JavaScript function(e) after the WebDriver atom isShown: hidden by
        /// display, visibility or opacity on it or an ancestor, without size, or
        /// clipped away by an ancestor's overflow. Checked against 2.0.9.0 with
        /// chromedriver 2.21 and 158 (tests\macros\probe_truth.vbs).
        /// </summary>
        const string SHOWN = @"function(e) {
  var tag = e.tagName.toUpperCase();
  if (tag === 'OPTION' || tag === 'OPTGROUP') {
    var select = e.closest('select');
    if (select) e = select;
  }
  if (e.tagName.toUpperCase() === 'INPUT' && (e.type || '').toLowerCase() === 'hidden')
    return false;
  if (e.tagName.toUpperCase() === 'NOSCRIPT')
    return false;
  var win = e.ownerDocument.defaultView;
  for (var p = e; p && p.nodeType === 1; p = p.parentElement || (p.parentNode && p.parentNode.host)) {
    var s = win.getComputedStyle(p);
    if (s.display === 'none') return false;
    if (s.opacity === '0') return false;
  }
  var style = win.getComputedStyle(e);
  if (style.visibility === 'hidden' || style.visibility === 'collapse')
    return false;
  function positive(n) {
    var r = n.getBoundingClientRect();
    if (r.width > 0 && r.height > 0) return true;
    if (n.tagName && n.tagName.toUpperCase() === 'PATH' && (r.width > 0 || r.height > 0)) return true;
    if (win.getComputedStyle(n).overflow === 'hidden') return false;
    for (var c = n.firstChild; c; c = c.nextSibling) {
      if (c.nodeType === 3 && /\S/.test(c.nodeValue)) return true;
      if (c.nodeType === 1 && positive(c)) return true;
    }
    return false;
  }
  var html = e.ownerDocument.documentElement, body = e.ownerDocument.body;
  var htmlOverflow = win.getComputedStyle(html).overflow;
  // 'hidden', 'scroll' or 'none': whether the ancestors that clip their
  // content (overflow other than visible) leave the element's box in sight.
  function overflowState(el) {
    var region = el.getBoundingClientRect();
    var fixed = false;
    function canClip(c, position) {
      if (c === html) return true;
      var cs = win.getComputedStyle(c);
      if (cs.display.indexOf('inline') === 0) return false;
      if (position === 'absolute' && cs.position === 'static') return false;
      return true;
    }
    function clipParent(x) {
      var position = win.getComputedStyle(x).position;
      if (position === 'fixed') { fixed = true; return x === html ? null : html; }
      var p = x.parentElement;
      while (p && !canClip(p, position)) p = p.parentElement;
      return p;
    }
    function overflowOf(x) {
      var o = x;
      if (htmlOverflow === 'visible') {
        if (x === html && body) o = body;
        else if (x === body) return { x: 'visible', y: 'visible' };
      }
      var cs = win.getComputedStyle(o);
      var r = { x: cs.overflowX, y: cs.overflowY };
      if (x === html) {
        if (r.x === 'visible') r.x = 'auto';
        if (r.y === 'visible') r.y = 'auto';
      }
      return r;
    }
    // The atom takes the viewport for the rectangle of <html>.
    function rectOf(x) {
      if (x !== html) return x.getBoundingClientRect();
      return { left: 0, top: 0, width: html.clientWidth, height: html.clientHeight };
    }
    function scrollOf(x) {
      return x === html ? { x: win.pageXOffset, y: win.pageYOffset } : { x: x.scrollLeft, y: x.scrollTop };
    }
    for (var c = clipParent(el); c; c = clipParent(c)) {
      var ov = overflowOf(c);
      if (ov.x === 'visible' && ov.y === 'visible') continue;
      var cr = rectOf(c);
      if (cr.width === 0 || cr.height === 0) return 'hidden';
      var ux = region.right < cr.left, uy = region.bottom < cr.top;
      if ((ux && ov.x === 'hidden') || (uy && ov.y === 'hidden')) return 'hidden';
      if ((ux && ov.x !== 'visible') || (uy && ov.y !== 'visible')) {
        var sc = scrollOf(c);
        if ((region.right < cr.left - sc.x && ov.x !== 'visible') || (region.bottom < cr.top - sc.y && ov.y !== 'visible'))
          return 'hidden';
        return overflowState(c) === 'hidden' ? 'hidden' : 'scroll';
      }
      var ox = region.left >= cr.left + cr.width, oy = region.top >= cr.top + cr.height;
      if ((ox && ov.x === 'hidden') || (oy && ov.y === 'hidden')) return 'hidden';
      if ((ox && ov.x !== 'visible') || (oy && ov.y !== 'visible')) {
        if (fixed) {
          var ds = scrollOf(c);
          if (region.left >= html.scrollWidth - ds.x || region.right >= html.scrollHeight - ds.y) return 'hidden';
        }
        return overflowState(c) === 'hidden' ? 'hidden' : 'scroll';
      }
    }
    return 'none';
  }
  // Clipped away, and so is every child that has a size.
  function hiddenByOverflow(x) {
    if (overflowState(x) !== 'hidden') return false;
    for (var c = x.firstElementChild; c; c = c.nextElementSibling)
      if (!hiddenByOverflow(c) && positive(c)) return false;
    return true;
  }
  return positive(e) && !hiddenByOverflow(e);
}";

        /// <summary>function(): whether a form control is enabled (the atom isEnabled).</summary>
        public const string IS_ENABLED = @"function() {" + CHECK_ATTACHED + @"
  if (/^(BUTTON|INPUT|OPTGROUP|OPTION|SELECT|TEXTAREA|FIELDSET)$/.test(this.tagName.toUpperCase()))
    return !this.matches(':disabled');
  return true;
}";

        /// <summary>
        /// function(): whether an OPTION is selected or a checkbox or radio
        /// button is checked; false for any other element, a text input or a
        /// div alike (2.0.9.0 with chromedriver 2.21 and 158).
        /// </summary>
        public const string IS_SELECTED = @"function() {" + CHECK_ATTACHED + @"
  var tag = this.tagName.toUpperCase();
  if (tag === 'OPTION') return !!this.selected;
  if (tag === 'INPUT' && /^(checkbox|radio)$/i.test(this.type)) return !!this.checked;
  return false;
}";

        /// <summary>
        /// function(scroll): the element's rectangle. x and y are relative to
        /// the viewport (vx, vy) and to the document (x, y). With scroll, the
        /// element is scrolled into view first.
        /// </summary>
        public const string RECT = @"function(scroll) {" + CHECK_ATTACHED + @"
  if (scroll) {
    var v = this.getBoundingClientRect(), win = this.ownerDocument.defaultView;
    if (v.top < 0 || v.left < 0 || v.bottom > win.innerHeight || v.right > win.innerWidth)
      this.scrollIntoView({ block: 'end', inline: 'nearest' });
  }
  var r = this.getBoundingClientRect(), w = this.ownerDocument.defaultView;
  return { x: r.left + w.pageXOffset, y: r.top + w.pageYOffset, vx: r.left, vy: r.top, width: r.width, height: r.height };
}";

        /// <summary>
        /// function(name): the computed value of a CSS property; colours are
        /// given as rgba(r, g, b, a), as the WebDriver atom gives them.
        /// </summary>
        public const string CSS_VALUE = @"function(name) {" + CHECK_ATTACHED + @"
  var v = this.ownerDocument.defaultView.getComputedStyle(this).getPropertyValue(name);
  return (v || '').replace(/rgb\((\s*\d+\s*),(\s*\d+\s*),(\s*\d+\s*)\)/g, function(m, r, g, b) {
    return 'rgba(' + r.trim() + ', ' + g.trim() + ', ' + b.trim() + ', 1)';
  });
}";

        /// <summary>
        /// function(): submits the form of the element as the atom does: fires
        /// submit, then submits unless a handler cancelled it.
        /// </summary>
        public const string SUBMIT = @"function() {" + CHECK_ATTACHED + @"
  var form = this.tagName.toUpperCase() === 'FORM' ? this : (this.form || this.closest('form'));
  if (!form)
    throw new Error('WD:7:no such element: Element was not in a form, so could not submit.');
  var ev = new Event('submit', { bubbles: true, cancelable: true });
  if (form.dispatchEvent(ev))
    HTMLFormElement.prototype.submit.call(form);
}";

        /// <summary>
        /// function(id): `this` is a document. The FRAME or IFRAME given by
        /// index (number) or by name or id (string), or null.
        /// </summary>
        public const string FIND_FRAME = @"function(id) {
  var frames = this.querySelectorAll('frame, iframe');
  if (typeof id === 'number')
    return frames[id] || null;
  for (var i = 0; i < frames.length; i++)
    if (frames[i].name === id) return frames[i];
  for (var j = 0; j < frames.length; j++)
    if (frames[j].id === id) return frames[j];
  return null;
}";

        /// <summary>function(): `this` is a document. The focused element, or the body.</summary>
        public const string ACTIVE_ELEMENT = @"function() {
  return this.activeElement || this.body;
}";

        /// <summary>
        /// function(): `this` is a document. Its source as 2.0.9.0 gives it with
        /// the chromedriver of the installed Chrome (158): the root element's
        /// markup, without the doctype. (chromedriver 2.21 serialized the
        /// document as XML, with a doctype and an xmlns.)
        /// </summary>
        public const string PAGE_SOURCE = @"function() {
  return this.documentElement ? this.documentElement.outerHTML : '';
}";

        /// <summary>
        /// function(storage, action, key, value): `this` is a document.
        /// Reads or changes its localStorage or sessionStorage.
        /// </summary>
        public const string STORAGE = @"function(storage, action, key, value) {
  var s = this.defaultView[storage];
  switch (action) {
    case 'keys': var keys = []; for (var i = 0; i < s.length; i++) keys.push(s.key(i)); return keys;
    case 'get': return s.getItem(key);
    case 'set': s.setItem(key, value); return null;
    case 'remove': var old = s.getItem(key); s.removeItem(key); return old;
    case 'clear': s.clear(); return null;
    case 'size': return s.length;
  }
}";

        /// <summary>
        /// The start of the function that runs a macro's script (execute and
        /// execute_async); the script itself follows as a function body, then
        /// EXECUTE_END. Arguments: (args, isAsync, timeout, elements...). The
        /// elements the args refer to come as extra arguments, in place of
        /// {"__sb_element": index}. The result is {value, elements}, with the
        /// elements in value replaced by {"__sb_element": index} the same way.
        /// The script is part of the function source and not given to
        /// new Function, so that the page's Content Security Policy does not
        /// block it. Only one name (__sb_script) is in scope around it, so the
        /// script sees the page's globals as chromedriver's would.
        /// </summary>
        public const string EXECUTE_START = @"function() {
  var __sb_script = function() {
";

        /// <summary>The end of the function started by EXECUTE_START.</summary>
        public const string EXECUTE_END = @"
};
  return (" + EXECUTE_RUNNER + @").apply(null, [__sb_script].concat(Array.prototype.slice.call(arguments)));
}";

        /// <summary>Runs the script given as `f` (see EXECUTE_START).</summary>
        const string EXECUTE_RUNNER = @"function(f, args, isAsync, timeout) {
  var els = Array.prototype.slice.call(arguments, 4);
  function revive(v) {
    if (v === null || typeof v !== 'object') return v;
    if (Array.isArray(v)) return v.map(revive);
    if (typeof v.__sb_element === 'number') return els[v.__sb_element];
    var o = {};
    for (var k in v) if (Object.prototype.hasOwnProperty.call(v, k)) o[k] = revive(v[k]);
    return o;
  }
  var found = [], seen = [];
  function serialize(v) {
    if (v === undefined || v === null) return null;
    var t = typeof v;
    if (t === 'boolean' || t === 'number' || t === 'string') return v;
    if (t === 'function') return null;
    if (v.nodeType === 1 || v.nodeType === 9) {
      if (!v.isConnected)
        throw new Error('WD:10:stale element reference: element is not attached to the page document');
      var n = found.indexOf(v);
      if (n < 0) { n = found.length; found.push(v); }
      return { __sb_element: n };
    }
    if (seen.indexOf(v) !== -1)
      throw new Error('WD:17:javascript error: Converting circular structure to JSON');
    seen.push(v);
    var r;
    // A script's own arguments object comes back as a list too, as with
    // chromedriver ('return arguments;' in Selenium.Tests TS_ExecuteScript).
    if (Array.isArray(v) || v instanceof NodeList || v instanceof HTMLCollection ||
        Object.prototype.toString.call(v) === '[object Arguments]') {
      r = [];
      for (var i = 0; i < v.length; i++) r.push(serialize(v[i]));
    } else {
      r = {};
      for (var k in v) {
        var x;
        try { x = v[k]; } catch (e) { continue; }
        if (typeof x !== 'function') r[k] = serialize(x);
      }
    }
    seen.pop();
    return r;
  }
  function error(e) {
    var message = e && typeof e.message === 'string' ? e.message : String(e);
    if (/^WD:\d+:/.test(message)) return e;
    // 17 with 'javascript error: <message>', as 2.0.9.0 gets from the
    // chromedriver of the installed Chrome (2.21 gave 13 'unknown error').
    return new Error('WD:17:javascript error: ' + message);
  }
  var a = revive(args || []);
  if (!isAsync) {
    var res;
    try { res = f.apply(null, a); } catch (e) { throw error(e); }
    return { value: serialize(res), elements: found };
  }
  return new Promise(function(resolve, reject) {
    var timer = setTimeout(function() {
      reject(new Error('WD:28:asynchronous script timeout: result was not received in ' + (timeout / 1000) + ' seconds'));
    }, timeout);
    a.push(function(r) {
      clearTimeout(timer);
      try { resolve({ value: serialize(r), elements: found }); } catch (e) { reject(error(e)); }
    });
    try { f.apply(null, a); } catch (e) { clearTimeout(timer); reject(error(e)); }
  });
}";

        /// <summary>function(): document.readyState.</summary>
        public const string READY_STATE = "document.readyState";

    }

}
