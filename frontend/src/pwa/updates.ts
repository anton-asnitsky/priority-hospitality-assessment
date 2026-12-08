/**
 * F-67: the "New version available" state, set by the service worker registration and read by the prompt.
 * A tiny store instead of React context, because registration runs outside React (after the first render).
 */
type Apply = () => Promise<void>;

let pending: Apply | null = null;
const listeners = new Set<() => void>();

export function subscribeUpdate(listener: () => void): () => void {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** The function that activates the waiting version and reloads, or null while there is none. */
export function pendingUpdate(): Apply | null {
  return pending;
}

export function setPendingUpdate(apply: Apply | null): void {
  pending = apply;
  for (const listener of listeners) listener();
}
