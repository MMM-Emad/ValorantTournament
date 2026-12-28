import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { createMap, mapsQuery, setMapStatus, updateMap } from '../../api/maps'
import { errorMessage } from '../../lib/api'
import { toast } from '../../lib/toast'
import { Button, Field, Panel, Skeleton, SkeletonRegion } from '../../components/ui'
import type { MapDTO } from '../../types'

function MapCard({ map }: { map: MapDTO }) {
  const queryClient = useQueryClient()
  const [editing, setEditing] = useState(false)
  const [name, setName] = useState(map.name)
  const [imageUrl, setImageUrl] = useState(map.imageUrl)
  const editMutation = useMutation({
    mutationFn: () => updateMap(map.id, name.trim(), imageUrl.trim()),
    onSuccess: (result) => {
      if (!result.data.isSuccess) return
      toast.success(`${name.trim()} updated.`)
      setEditing(false)
      queryClient.invalidateQueries({ queryKey: ['maps'] })
    },
  })
  const mutation = useMutation({
    mutationFn: (isActive: boolean) => setMapStatus(map.id, isActive),
    onSuccess: (_result, isActive) => {
      toast.success(isActive ? `${map.name} is in the veto pool.` : `${map.name} is out of the veto pool.`)
      queryClient.invalidateQueries({ queryKey: ['maps'] })
    },
  })

  return (
    <div
      className={[
        'group cut-tl-br overflow-hidden border bg-surface/50 transition-all duration-300',
        map.isActive ? 'border-line hover:border-val-red/70' : 'border-line/60 opacity-45 hover:opacity-80',
      ].join(' ')}
    >
      <div className="relative aspect-[16/9] bg-ink-deep overflow-hidden">
        <img
          src={map.imageUrl}
          alt={map.name}
          loading="lazy"
          className="h-full w-full object-cover transition-transform duration-500 group-hover:scale-105"
          onError={(e) => {
            e.currentTarget.style.visibility = 'hidden'
          }}
        />
        <div className="absolute inset-0 bg-gradient-to-t from-surface via-transparent to-transparent" />

        <span
          className={[
            'absolute left-3 top-3 px-2 py-1 text-xs uppercase tracking-[0.08em]',
            map.isActive ? 'bg-val-red text-ink-deep' : 'bg-surface-2 text-val-muted',
          ].join(' ')}
        >
          {map.isActive ? 'Active' : 'Off'}
        </span>
      </div>

      <div className="flex items-center justify-between gap-3 px-4 py-3">
        <span className="uppercase tracking-[0.08em]">{map.name}</span>
        <span className="flex items-center gap-4">
          <button
            onClick={() => {
              setName(map.name)
              setImageUrl(map.imageUrl)
              setEditing((open) => !open)
            }}
            className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
          >
            Edit
          </button>
          <button
            onClick={() => mutation.mutate(!map.isActive)}
            disabled={mutation.isPending}
            className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red disabled:opacity-40"
          >
            {map.isActive ? 'Turn off' : 'Turn on'}
          </button>
        </span>
      </div>

      {editing && (
        <form
          onSubmit={(e) => {
            e.preventDefault()
            editMutation.mutate()
          }}
          className="space-y-3 border-t border-line px-4 py-3"
        >
          <Field
            label="Name"
            required
            maxLength={60}
            value={name}
            onChange={(e) => setName(e.target.value)}
          />
          <Field
            label="Image URL"
            required
            type="url"
            pattern="https://.*"
            title="An https:// link"
            maxLength={300}
            value={imageUrl}
            onChange={(e) => setImageUrl(e.target.value)}
          />
          <div className="flex gap-4">
            <button
              type="submit"
              disabled={editMutation.isPending}
              className="text-xs uppercase tracking-[0.08em] text-val-red transition-colors disabled:opacity-40"
            >
              {editMutation.isPending ? 'Saving...' : 'Save'}
            </button>
            <button
              type="button"
              onClick={() => setEditing(false)}
              className="text-xs uppercase tracking-[0.08em] text-val-muted transition-colors hover:text-val-red"
            >
              Cancel
            </button>
          </div>
          {(editMutation.isError || (editMutation.data && !editMutation.data.data.isSuccess)) && (
            <p className="text-xs text-val-red">
              {editMutation.isError
                ? errorMessage(editMutation.error)
                : editMutation.data?.data.message}
            </p>
          )}
        </form>
      )}

      {/* The API refuses an eighth active map, and without this line the card
          simply did nothing when it happened. */}
      {mutation.isError && (
        <p className="border-t border-line px-4 py-2 text-xs text-val-red">
          {errorMessage(mutation.error)}
        </p>
      )}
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
      toast.success(result.data.message || 'Map added.')
      setName('')
      setImageUrl('')
      setFormError('')
      queryClient.invalidateQueries({ queryKey: ['maps'] })
    },
    onError: (err) => setFormError(errorMessage(err)),
  })

  const activeCount = data?.filter((m) => m.isActive).length ?? 0
  const ready = activeCount === 7

  return (
    <div className="mx-auto max-w-6xl px-5 py-12">
      <div className="flex items-center gap-3">
        <span className="h-px w-10 bg-val-red" />
        <p className="label">Admin</p>
      </div>

      <div className="mt-5 flex flex-wrap items-end justify-between gap-6">
        <h1 className="text-5xl">Map pool</h1>

        <div className="cut-tl-br border border-line bg-surface/50 px-5 py-3">
          <p className="text-xs uppercase tracking-[0.08em] text-val-muted">Veto pool</p>
          <p className="mt-1 font-display text-2xl tabular">
            <span className={ready ? 'text-val-red' : 'text-val-white'}>{activeCount}</span>
            <span className="text-val-muted"> / 7</span>
            <span className="ml-3 text-xs uppercase tracking-[0.08em] text-val-muted">
              {ready ? 'Ready' : 'Not ready'}
            </span>
          </p>
        </div>
      </div>

      <Panel className="mt-8 p-5">
        <form
          onSubmit={(e) => {
            e.preventDefault()
            setFormError('')
            createMutation.mutate()
          }}
          className="flex flex-wrap items-end gap-4"
        >
          <div className="min-w-44 flex-1">
            <Field
              label="Name"
              required
              maxLength={60}
              value={name}
              onChange={(e) => setName(e.target.value)}
              placeholder="Ascent"
            />
          </div>

          <div className="min-w-64 flex-[2]">
            <Field
              label="Image URL"
              required
              type="url"
              pattern="https://.*"
              title="An https:// link"
              maxLength={300}
              value={imageUrl}
              onChange={(e) => setImageUrl(e.target.value)}
              placeholder="https://media.valorant-api.com/maps/.../splash.png"
            />
          </div>

          <Button type="submit" disabled={createMutation.isPending}>
            {createMutation.isPending ? 'Adding...' : 'Add map'}
          </Button>

          {formError && (
            <p className="w-full border-l-2 border-val-red bg-val-red/10 px-3 py-2 text-sm text-val-red">
              {formError}
            </p>
          )}
        </form>
      </Panel>

      <div className="mt-8">
        {isLoading && (
          <SkeletonRegion label="Loading maps" className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {Array.from({ length: 6 }, (_, i) => (
              <div key={i} aria-hidden className="cut-tl-br overflow-hidden border border-line bg-surface/50">
                <Skeleton className="aspect-[16/9] w-full" />
                <div className="flex items-center justify-between px-4 py-3">
                  <Skeleton className="h-4 w-24" />
                  <Skeleton className="h-3 w-16" />
                </div>
              </div>
            ))}
          </SkeletonRegion>
        )}
        {isError && (
          <p className="border-l-2 border-val-red bg-val-red/10 px-3 py-2 text-sm text-val-red">
            {errorMessage(error)}
          </p>
        )}

        {data && data.length === 0 && (
          <Panel className="px-6 py-14 text-center">
            <p className="text-xl font-semibold uppercase tracking-wide">No maps yet</p>
            <p className="mt-2 text-sm text-val-muted">
              Add the seven you want in the pool. Nothing here is ever deleted, only turned off.
            </p>
          </Panel>
        )}

        <div className="grid gap-5 sm:grid-cols-2 lg:grid-cols-3">
          {data?.map((map) => (
            <MapCard key={map.id} map={map} />
          ))}
        </div>
      </div>
    </div>
  )
}