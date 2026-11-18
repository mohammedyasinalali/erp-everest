import type { ReactNode } from 'react'

export default function StatBox({
  label,
  value,
  note,
  alert,
}: {
  label: string
  value: ReactNode
  note?: ReactNode
  alert?: boolean
}) {
  return (
    <div className={alert ? 'box alert' : 'box'}>
      <div className="lbl">{label}</div>
      <div className="val">{value}</div>
      {note}
    </div>
  )
}
