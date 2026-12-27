import { Link } from 'react-router-dom'
import { rupees } from '../api.js'
import { useShop } from '../shop.jsx'

export function cartTotals(cart) {
  const price = cart.reduce((sum, l) => sum + l.product.sellingPrice * l.quantity, 0)
  const gst = cart.reduce((sum, l) => sum + Math.round(l.product.sellingPrice * l.quantity * l.product.gstPercent) / 100, 0)
  return { price, gst, total: price + gst }
}

export function Totals({ cart }) {
  const t = cartTotals(cart)
  return (
    <>
      <div className="d-flex justify-content-between"><span>Price</span><span>{rupees(t.price)}</span></div>
      <div className="d-flex justify-content-between"><span>GST</span><span>{rupees(t.gst)}</span></div>
      <div className="d-flex justify-content-between"><span>Delivery</span><span>Free</span></div>
      <div className="d-flex justify-content-between fs-lg fw-bold border-top pt-2 mt-2"><span>Total</span><span>{rupees(t.total)}</span></div>
    </>
  )
}

export default function Cart() {
  const { cart, setQuantity } = useShop()
  if (cart.length === 0) return <p className="text-center py-5">Your cart is empty. <Link to="/">See products</Link></p>
  return (
    <>
      <h1 className="h3 mb-4">Cart</h1>
      <div className="row g-4">
        <div className="col-12 lg:col-8">
          {cart.map(({ product: p, quantity }) => (
            <div className="d-flex flex-wrap align-items-center gap-3 border-bottom py-3" key={p.productId}>
              <div className="me-auto"><strong>{p.productName}</strong><div className="fg-3 small">{rupees(p.sellingPrice)} each</div></div>
              <div className="d-flex align-items-center gap-2">
                <button className="btn btn-sm btn-outline theme-secondary" aria-label={`One less ${p.productName}`} onClick={() => setQuantity(p, quantity - 1)}>−</button>
                <span>{quantity}</span>
                <button className="btn btn-sm btn-outline theme-secondary" aria-label={`One more ${p.productName}`} disabled={quantity >= p.stockQuantity} onClick={() => setQuantity(p, quantity + 1)}>+</button>
              </div>
              <span className="money">{rupees(p.sellingPrice * quantity)}</span>
              <button className="btn btn-sm btn-text theme-danger" onClick={() => setQuantity(p, 0)}>Remove</button>
            </div>
          ))}
        </div>
        <div className="col-12 lg:col-4">
          <div className="card summary"><div className="card-body">
            <Totals cart={cart} />
            <Link className="btn btn-solid theme-primary w-100 mt-3" to="/checkout">Go to checkout</Link>
          </div></div>
        </div>
      </div>
    </>
  )
}
