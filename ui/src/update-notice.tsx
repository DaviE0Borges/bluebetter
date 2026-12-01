import { useInstallUpdate } from './use-panel'

export const UpdateNotice = ({ version }: { version: string }) => {
  const install = useInstallUpdate()
  // Once accepted, the app is closing: the button stays busy until it does.
  const isRestarting = install.isPending || install.isSuccess

  return (
    <section className="update" aria-label="Update">
      <p>Version {version} is ready.</p>
      <button type="button" className="action" data-primary disabled={isRestarting} onClick={() => install.mutate()}>
        {isRestarting ? 'Restarting…' : 'Restart to update'}
      </button>
      {install.isError && (
        <p className="alert" role="alert">The update did not start. Try again.</p>
      )}
    </section>
  )
}
