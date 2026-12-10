import { Compass } from 'lucide-react'
import { Link } from 'react-router-dom'
import { Empty } from '../components/ui'

export function NotFoundPage() {
  return (
    <div className="card">
      <Empty icon={<Compass size={24} />} title="Page not found" action={<Link className="btn btn-primary" to="/students">Go to Students</Link>}>
        The address may be wrong.
      </Empty>
    </div>
  )
}
