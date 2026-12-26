import { useRouter } from '@tanstack/react-router';
import { Page, takeFocusNext } from './Page';
import { TryAgain } from './TryAgain';

/** In place of a page that could not be loaded, or that broke while it was drawn. */
export function PageProblem({ title }: { title: string }) {
  const router = useRouter();

  return (
    <Page title={title}>
      <div className="compare__state">
        <TryAgain
          retry={() => {
            takeFocusNext();
            void router.invalidate();
          }}
        />
      </div>
    </Page>
  );
}
