import { render } from '@testing-library/react';
import { RouterProvider } from 'react-router-dom';
import { AppProviders } from '../AppProviders';
import { createQueryClient } from '../queryClient';
import { createTestRouter } from '../router';

export function renderApp(path = '/') {
  const client = createQueryClient();
  client.setDefaultOptions({ queries: { retry: false, gcTime: 0 } });
  return render(
    <AppProviders client={client}>
      <RouterProvider router={createTestRouter([path])} />
    </AppProviders>,
  );
}
