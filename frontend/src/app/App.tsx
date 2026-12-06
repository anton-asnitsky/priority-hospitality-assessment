import styles from './App.module.css';

/**
 * F-01 placeholder shell. F-20 replaces it with the router, providers (AntD, TanStack Query, auth)
 * and layout described in docs/architecture/frontend.md.
 */
export function App() {
  return (
    <main className={styles.shell}>
      <h1>Grand Hotel</h1>
      <p>Booking platform - coming soon.</p>
    </main>
  );
}
