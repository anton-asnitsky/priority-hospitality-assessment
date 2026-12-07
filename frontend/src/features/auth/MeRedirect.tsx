import { Navigate } from 'react-router';
import { useAuth } from './session.ts';

/** `/me` -> the signed-in guest's dashboard; Staff/Admin have no guest id and go to search. */
export function MeRedirect() {
  const { session } = useAuth();
  return <Navigate to={session?.guestId ? `/guest/${session.guestId}` : '/search'} replace />;
}
