// Copyright (c) 2026, the SeleniumBasic fork contributors. BSD-3-Clause (see LICENSE.txt).

namespace Selenium.Core.Cdp {

    /// <summary>
    /// Functions run in the page with Runtime.callFunctionOn. `this` is the
    /// element (or the document) the command applies to. Errors are thrown as
    /// "WD:<status>:<message>" so that the server can answer with the JSON Wire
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
        /// getVisibleText gives it (to be checked against chromedriver).
        /// </summary>
        public const string TEXT = @"function() {" + CHECK_ATTACHED + @"
  var e = this;
  if (e.checkVisibility && !e.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true }))
    return '';
  var text = (e.innerText || '').replace(/ /g, ' ');
  var lines = text.split('\n');
  for (var i = 0; i < lines.length; i++)
    lines[i] = lines[i].replace(/^[ \t\r]+|[ \t\r]+$/g, '');
  return lines.join('\n').replace(/^\n+|\n+$/g, '');
}";

        /// <summary>function(): scrolls the element into view when it is not fully visible.</summary>
        public const string SCROLL_INTO_VIEW = @"function() {" + CHECK_ATTACHED + @"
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
  var hit = document.elementFromPoint(x, y);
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

        /// <summary>function(): document.readyState.</summary>
        public const string READY_STATE = "document.readyState";

    }

}
