import { Link, Navigate, useLocation } from 'react-router-dom'
import { post } from '../api.js'
import { useAction, useShop } from '../shop.jsx'
import { AddressFields, ErrorBox, Field, formValues } from '../ui.jsx'

function AccountForm({ title, path, button, children, footer }) {
  const { user, setUser, isStaff } = useShop()
  const location = useLocation()
  const { busy, error, run } = useAction()
  if (user) return <Navigate to={location.state?.from ?? (isStaff ? '/admin' : '/')} replace />

  const submit = e => {
    e.preventDefault()
    const values = formValues(e.currentTarget)
    run(async () => setUser(await post(path, values)))
  }
  return (
    <form className="narrow" onSubmit={submit}>
      <h1 className="h3 mb-4">{title}</h1>
      <ErrorBox text={error} />
      <div className="row g-3">{children}</div>
      <button className="btn btn-solid theme-primary w-100 my-4" disabled={busy}>{button}</button>
      <p className="text-center">{footer(location.state)}</p>
    </form>
  )
}

export const Login = () => (
  <AccountForm title="Log in" path="/auth/login" button="Log in" footer={s => <>New here? <Link to="/register" state={s}>Create an account</Link></>}>
    <Field label="Email or user name" name="login" required autoComplete="username" />
    <Field label="Password" name="password" type="password" required autoComplete="current-password" />
  </AccountForm>
)

export const Register = () => (
  <AccountForm title="Create an account" path="/auth/register" button="Create account" footer={s => <>Have an account? <Link to="/login" state={s}>Log in</Link></>}>
    <Field label="Name" name="fullName" required maxLength="100" autoComplete="name" />
    <Field label="Email" name="email" type="email" required maxLength="50" autoComplete="email" />
    <Field label="Password (8 characters or more)" name="password" type="password" required minLength="8" autoComplete="new-password" />
    <AddressFields />
  </AccountForm>
)
