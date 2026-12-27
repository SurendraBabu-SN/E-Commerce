import { useState } from 'react'
import { Navigate } from 'react-router-dom'
import { post } from '../api.js'
import { useAction, useLoad, useShop } from '../shop.jsx'
import { AddressFields, ErrorBox, Field, Loading, formValues } from '../ui.jsx'
import { Totals } from './Cart.jsx'

export default function Checkout() {
  const { cart, clearCart, user } = useShop()
  const { data: address, error: loadError } = useLoad('/auth/address')
  const { busy, error, run } = useAction()
  const [orderId, setOrderId] = useState(null)

  if (orderId) return <Navigate to={'/pay/' + orderId} replace />
  if (cart.length === 0) return <Navigate to="/cart" replace />
  if (address === undefined && !loadError) return <Loading />

  const submit = e => {
    e.preventDefault()
    const values = formValues(e.currentTarget)
    run(async () => {
      const items = cart.map(l => ({ productId: l.product.productId, quantity: l.quantity }))
      setOrderId(await post('/orders', { ...values, items }))
      clearCart()
    })
  }

  return (
    <form className="row g-4" onSubmit={submit}>
      <div className="col-12 lg:col-8">
        <h1 className="h3 mb-4">Delivery address</h1>
        <ErrorBox text={error || loadError} />
        <div className="row g-3">
          <Field label="Name" name="shipToName" defaultValue={address?.customerName ?? user.fullName} required maxLength="150" />
          <AddressFields start={address ?? {}} />
        </div>
      </div>
      <div className="col-12 lg:col-4">
        <div className="card summary"><div className="card-body">
          <Totals cart={cart} />
          <button className="btn btn-solid theme-primary w-100 mt-3" disabled={busy}>{busy ? 'Please wait...' : 'Continue to payment'}</button>
        </div></div>
      </div>
    </form>
  )
}
