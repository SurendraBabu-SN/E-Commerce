import { useState } from 'react'
import { rupees } from '../api.js'
import { useLoad, useShop } from '../shop.jsx'
import { ErrorBox, Loading } from '../ui.jsx'

const icons = { Electronics: 'bi-mouse2', Clothing: 'bi-handbag', Home: 'bi-house-heart', Grocery: 'bi-basket2' }

export default function Home() {
  const [text, setText] = useState('')
  const [search, setSearch] = useState('')
  const { data, error } = useLoad('/products?search=' + encodeURIComponent(search))
  const { cart, setQuantity, isStaff } = useShop()

  return (
    <>
      <div className="d-flex flex-wrap gap-3 align-items-center mb-4">
        <h1 className="h3 mb-0 me-auto">Products</h1>
        <form className="d-flex gap-2" onSubmit={e => { e.preventDefault(); setSearch(text) }}>
          <input className="form-control" type="search" aria-label="Search products" placeholder="Search products" value={text} onChange={e => setText(e.target.value)} />
          <button className="btn btn-solid theme-primary">Search</button>
        </form>
      </div>
      <ErrorBox text={error} />
      {!data && !error && <Loading />}
      {data?.length === 0 && <p>No products found.</p>}
      <div className="row g-4">
        {data?.map(p => {
          const inCart = cart.find(l => l.product.productId === p.productId)?.quantity ?? 0
          return (
            <div className="col-12 sm:col-6 lg:col-4" key={p.productId}>
              <div className="card h-100">
                <div className="card-body d-flex flex-column gap-2">
                  <div className="product-picture"><i className={'bi ' + (icons[p.category] ?? 'bi-box-seam')} /></div>
                  <h2 className="h5 mb-0">{p.productName}</h2>
                  <div className="fg-3 small">{p.category}</div>
                  <div><strong>{rupees(p.sellingPrice)}</strong> <span className="fg-3 small">+ {p.gstPercent}% GST</span></div>
                  {p.stockQuantity === 0
                    ? <span className="fg-danger mt-auto">Out of stock</span>
                    : !isStaff && (
                      <button className="btn btn-solid theme-primary mt-auto" disabled={inCart >= p.stockQuantity} onClick={() => setQuantity(p, inCart + 1)}>
                        Add to cart{inCart > 0 && ` (${inCart})`}
                      </button>)}
                </div>
              </div>
            </div>
          )
        })}
      </div>
    </>
  )
}
