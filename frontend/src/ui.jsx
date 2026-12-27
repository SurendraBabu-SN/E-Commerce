import { states } from './api.js'

export const ErrorBox = ({ text }) => text ? <div className="alert theme-danger mb-3" role="alert">{text}</div> : null
export const Loading = () => <p className="fg-3 py-5 text-center">Loading...</p>

const good = ['Paid', 'Success', 'Delivered', 'Received', 'Refunded', 'IN', 'Approved']
const bad = ['Cancelled', 'Failed', 'Rejected']
export const Badge = ({ text }) =>
  <span className={`badge badge-subtle theme-${good.includes(text) ? 'success' : bad.includes(text) ? 'danger' : 'warning'}`}>
    {String(text).replace(/([a-z])([A-Z])/g, '$1 $2')}
  </span>

export function Field({ label, name, className = 'col-12', ...rest }) {
  return (
    <div className={className}>
      <label className="form-label" htmlFor={name}>{label}</label>
      <input className="form-control" id={name} name={name} {...rest} />
    </div>
  )
}

export function AddressFields({ start = {} }) {
  return (
    <>
      <Field label="Phone" name="phone" type="tel" defaultValue={start.phone} required minLength="10" maxLength="15" className="col-12 md:col-6" />
      <Field label="PIN code" name="pinCode" defaultValue={start.pinCode} required pattern="[0-9]{6}" title="6 numbers" inputMode="numeric" className="col-12 md:col-6" />
      <Field label="Address" name="addressLine" defaultValue={start.addressLine} required maxLength="250" />
      <Field label="City" name="city" defaultValue={start.city} required maxLength="80" className="col-12 md:col-6" />
      <div className="col-12 md:col-6">
        <label className="form-label" htmlFor="stateName">State</label>
        <select className="form-control" id="stateName" name="stateName" defaultValue={start.stateName ?? ''} required>
          <option value="">Choose</option>
          {states.map(s => <option key={s}>{s}</option>)}
        </select>
      </div>
    </>
  )
}

export const formValues = form => Object.fromEntries(new FormData(form))
