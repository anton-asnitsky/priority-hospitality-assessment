/**
 * CSP style nonce (ADR 0016 / ADR 0009, D-14): the frontend nginx puts a fresh nonce into the CSP header of every
 * index.html response and into `<meta name="csp-nonce">`. AntD's ConfigProvider stamps it on the theme `<style>`
 * elements it still injects, so `style-src` needs no `'unsafe-inline'`. Absent in the Vite dev server and in tests.
 */
export function cspNonce(): string | undefined {
  const value = document.querySelector<HTMLMetaElement>('meta[name="csp-nonce"]')?.content.trim();
  return value && /^[A-Za-z0-9+/=_-]{16,128}$/.test(value) ? value : undefined;
}

/**
 * Two AntD dependencies inject a `<style>` through `@rc-component/util` without passing the ConfigProvider nonce:
 * the Modal scroll lock (`html body { overflow-y: hidden }`) and the scrollbar-width probe (`#rc-scrollbar-measure-*`).
 * This stamps the nonce on exactly those, before insertion (CSP is checked when the element is inserted). Any other
 * nonce-less `<style>` is left alone, so it is still blocked and reported. Scripts are `script-src 'self'` only, so
 * only the SPA's own code can reach this path.
 */
// Whole-text matches: a style that only starts like these (and smuggles more rules) is not stamped.
// Remove once @rc-component/util passes the nonce through updateCSS.
const KNOWN_UNNONCED_STYLES = [
  /^html body \{[^{}<]*\}$/,
  /^#rc-scrollbar-measure-[\w-]+::-webkit-scrollbar \{[^{}<]*\}$/,
];

export function stampKnownStyles(nonce: string | undefined): void {
  if (!nonce) return;
  const stamp = (node: Node) => {
    if (
      node instanceof HTMLStyleElement &&
      !node.nonce &&
      KNOWN_UNNONCED_STYLES.some((pattern) => pattern.test(node.textContent.trim()))
    ) {
      node.nonce = nonce;
    }
  };
  /* eslint-disable @typescript-eslint/unbound-method -- the originals are re-bound with call() below */
  const appendChild = Node.prototype.appendChild;
  const insertBefore = Node.prototype.insertBefore;
  /* eslint-enable @typescript-eslint/unbound-method */
  Node.prototype.appendChild = function <T extends Node>(this: Node, node: T): T {
    stamp(node);
    return appendChild.call(this, node) as T;
  };
  Node.prototype.insertBefore = function <T extends Node>(this: Node, node: T, child: Node | null): T {
    stamp(node);
    return insertBefore.call(this, node, child) as T;
  };
}
