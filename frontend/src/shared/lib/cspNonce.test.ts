import { afterEach, describe, expect, it } from 'vitest';
import { cspNonce, stampKnownStyles } from './cspNonce.ts';

function setMeta(content: string | null) {
  document.head.querySelector('meta[name="csp-nonce"]')?.remove();
  if (content === null) return;
  const meta = document.createElement('meta');
  meta.name = 'csp-nonce';
  meta.content = content;
  document.head.append(meta);
}

describe('cspNonce', () => {
  afterEach(() => {
    setMeta(null);
  });

  it('reads the nonce nginx renders into index.html', () => {
    setMeta('0123456789abcdef0123456789abcdef');
    expect(cspNonce()).toBe('0123456789abcdef0123456789abcdef');
  });

  it.each([null, '', '   ', 'short', '"><script>', '$request_id'])(
    'ignores a missing or malformed value (%s)',
    (value) => {
      setMeta(value);
      expect(cspNonce()).toBeUndefined();
    },
  );
});

describe('stampKnownStyles', () => {
  const nonce = '0123456789abcdef0123456789abcdef';
  // eslint-disable-next-line @typescript-eslint/unbound-method -- restored as-is after the suite
  const original = { appendChild: Node.prototype.appendChild, insertBefore: Node.prototype.insertBefore };

  afterEach(() => {
    Node.prototype.appendChild = original.appendChild;
    Node.prototype.insertBefore = original.insertBefore;
    document.head.querySelectorAll('style').forEach((style) => {
      style.remove();
    });
  });

  function style(css: string): HTMLStyleElement {
    const element = document.createElement('style');
    element.innerHTML = css;
    return element;
  }

  it('stamps the nonce on the Modal scroll lock and the scrollbar probe only', () => {
    stampKnownStyles(nonce);
    const lock = document.head.appendChild(style('\nhtml body {\n  overflow-y: hidden;\n}'));
    const probe = document.head.insertBefore(style('\n#rc-scrollbar-measure-abc12::-webkit-scrollbar {\n}'), null);
    const other = document.head.appendChild(style('body { background: red }'));
    const smuggled = document.head.appendChild(style('html body { overflow-y: hidden; } body { background: red }'));

    expect(lock.nonce).toBe(nonce);
    expect(probe.nonce).toBe(nonce);
    expect(other.nonce).toBe('');
    expect(smuggled.nonce).toBe('');
  });

  it('does nothing without a nonce', () => {
    stampKnownStyles(undefined);
    // eslint-disable-next-line @typescript-eslint/unbound-method -- identity check only
    expect(Node.prototype.appendChild).toBe(original.appendChild);
  });
});
