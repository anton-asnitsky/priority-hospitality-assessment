import { Navigate } from 'react-router';
import { useViewer } from '../../pwa/context.ts';

/** `/me`: a guest's own history (also the owner of the saved bookings offline, F-67); anyone else goes to search. */
export function MeRedirect() {
  const viewer = useViewer();
  return <Navigate to={viewer?.guestId ? `/guest/${viewer.guestId}` : '/search'} replace />;
}
