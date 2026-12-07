import { Spin } from 'antd';
import { lazy, Suspense } from 'react';

const ErrorPages = import('./ErrorPages.tsx');
const LazyNotFound = lazy(async () => ({ default: (await ErrorPages).NotFoundPage }));
const LazyRouteError = lazy(async () => ({ default: (await ErrorPages).RouteError }));

export function NotFoundPage() {
  return (
    <Suspense fallback={<Spin />}>
      <LazyNotFound />
    </Suspense>
  );
}

export function RouteError() {
  return (
    <Suspense fallback={<Spin />}>
      <LazyRouteError />
    </Suspense>
  );
}
