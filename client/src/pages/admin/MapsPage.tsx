import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { createMap, mapsQuery, setMapStatus } from '../../api/maps'
import { errorMessage } from '../../lib/api'
import type { MapDTO } from '../../types'

function MapCard({ map }: { map: MapDTO }) {
  const queryClient = useQueryClient()
  const mutation = useMutation({
    mutationFn: (isActive: boolean) => setMapStatus(map.id, isActive),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['maps'] }),
  })

  return (
    <div
      className={[
        'chamfer-sm border bg-surface overflow-hidden transition-colors',
        map.isActive ? 'border-line' : 'border-line/50 opacity-50',
      ].join(' ')}
    >
      <div className="relative aspect-[16/10] bg-ink-deep">
        <img
          src={map.imageUrl}
          alt={map.name}
          loading="lazy"
          className="h-full w-full object-cover"
          onError={(e) => {
            e.currentTarget.style.visibility = 'hidden'
          }}
        />
        <span
          className={[
            'absolute left-0 top-0 px-2 py-1 font-display text-[10px] uppercase tracking-widest',
            map.isActive ? 'bg-val-red text-ink-deep' : 'bg-surface-2 text-val-muted',
          ].join(' ')}
        >
          {map.isActive ? 'Active' : 'Off'}
        </span>
      </div>

      <div className="flex items-center justify-between gap-3 px-4 py-3">
        <span className="font-display uppercase tracking-wider">{map.name}</span>
        <button
          onClick={() => mutation.mutate(!map.isActive)}
          disabled={mutation.isPending}
          className="text-xs uppercase tracking-widest text-val-muted hover:text-val-red disabled:opacity-50 transition-colors"
        >
          {map.isActive ? 'Turn off' : 'Turn on'}
        </button>
      </div>
    </div>
  )
}

export default function MapsPage() {
  const queryClient = useQueryClient()
  const { data, isLoading, isError, error } = useQuery(mapsQuery)

  const [name, setName] = useState('')
  const [imageUrl, setImageUrl] = useState('')
  const [formError, setFormError] = useState('')

  const createMutation = useMutation({
    mutationFn: () => createMap(name.trim(), imageUrl.trim()),
    onSuccess: (result) => {
      if (!result.data.isSuccess) {
        setFormError(result.data.message ?? 'Could not add the map.')
        return
      }
      setName('')
      setImageUrl('')
      setFormError('')
      queryClient.invalidateQueries({ queryKey: ['maps'] })
    },
    onError: (err) => setFormError(errorMessage(err)),
  })

  const activeCount = data?.filter((m) => m.isActive).length ?? 0

  return (
    <div>
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <p className="font-display uppercase tracking-[0.3em] text-val-red text-sm">Admin</p>
          <h1 className="mt-3 text-4xl">Maps</h1>
        </div>
        <p className="text-sm text-val-muted">
          <span className={activeCount === 7 ? 'text-val-red font-semibold' : 'text-val-white'}>
            {activeCount}
          </span>{' '}
          active / 7 needed for veto
        </p>
      </div>

      <form
        onSubmit={(e) => {
          e.preventDefault()
          setFormError('')
          createMutation.mutate()
        }}
        className="chamfer-sm mt-8 border border-line bg-surface p-4 flex flex-wrap items-end gap-3"
      >
        <label className="flex-1 min-w-40">
          <span className="text-xs uppercase tracking-widest text-val-muted">Name</span>
          <input
            required
            maxLength={60}
            value={name}
            onChange={(e) => setName(e.target.value)}
            placeholder="Ascent"
            className="mt-2 w-full chamfer-sm bg-ink border border-line px-3 py-2 outline-none focus:border-val-red"
          />
        </label>

        <label className="flex-[2] min-w-60">
          <span className="text-xs uppercase tracking-widest text-val-muted">Image URL</span>
          <input
            required
            maxLength={300}
            value={imageUrl}
            onChange={(e) => setImageUrl(e.target.value)}
            placeholder="https://â€¦"
            className="mt-2 w-full chamfer-sm bg-ink border border-line px-3 py-2 outline-none focus:border-val-red"
          />
        </label>

        <button
          type="submit"
          disabled={createMutation.isPending}
          className="chamfer bg-val-red px-5 py-2 font-display uppercase tracking-widest text-ink-deep hover:bg-val-red/90 disabled:opacity-50 transition-colors"
        >
          {createMutation.isPending ? 'Addingâ€¦' : 'Add map'}
        </button>

        {formError && <p className="w-full text-sm text-val-red">{formError}</p>}
      </form>

      <div className="mt-8">
        {isLoading && <p className="text-val-muted">Loadingâ€¦</p>}
        {isError && <p className="text-val-red">{errorMessage(error)}</p>}

        {data && data.length === 0 && (
          <p className="text-val-muted">No maps yet. Add the seven you want in the pool.</p>
        )}

        <div className="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          {data?.map((map) => (
            <MapCard key={map.id} map={map} />
          ))}
        </div>
      </div>
    </div>
  )
}
