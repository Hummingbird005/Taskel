import { countLabel } from '../lib/text'
import { useServerProblems } from '../lib/useServerProblems'
import { ADMIN_PAGE } from '../lib/adminLinks'
import Icon from './Icon'

/** An administrator's way to the administration, with how many things need them there. */
export default function AdminLink() {
  const problems = useServerProblems().length
  const waiting = problems > 0 ? countLabel(problems, 'problemă de verificat', 'probleme de verificat') : undefined
  return (
    <li>
      <a className="nav-item" href={ADMIN_PAGE} title={waiting}>
        <Icon name="shield" />
        <span className="nav-label">Administrare</span>
        {waiting && (
          <span className="nav-count danger">
            <span aria-hidden="true">{problems}</span>
            <span className="visually-hidden">{waiting}</span>
          </span>
        )}
      </a>
    </li>
  )
}
