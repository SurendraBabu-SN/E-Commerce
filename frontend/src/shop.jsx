import { createContext, useCallback, useContext, useEffect, useState } from 'react'
import { get, post } from './api.js'

// Keeps the logged-in user and the cart for the whole app
const ShopContext = createContext(null)
export const useShop = () => useContext(ShopContext)

const readCart = () => {
  try { return JSON.parse(localStorage.getItem('cart')) ?? [] } catch { return [] }
}

export function ShopProvider({ children }) {
  const [user, setUser] = useState(undefined)   // undefined = still checking, null = not logged in
  const [cart, setCart] = useState(readCart)    // [{ product, quantity }]

  useEffect(() => { get('/auth/me').then(setUser).catch(() => setUser(null)) }, [])
  useEffect(() => { try { localStorage.setItem('cart', JSON.stringify(cart)) } catch { /* storage is off */ } }, [cart])

  const setQuantity = (product, quantity) => setCart(old => {
    const limited = Math.min(quantity, product.stockQuantity, 100)
    const others = old.filter(l => l.product.productId !== product.productId)
    if (limited < 1) return others
    return old.length === others.length
      ? [...old, { product, quantity: limited }]
      : old.map(l => l.product.productId === product.productId ? { product, quantity: limited } : l)
  })

  return (
    <ShopContext.Provider value={{
      user, setUser, cart, setQuantity,
      clearCart: () => setCart([]),
      logout: async () => { await post('/auth/logout'); setUser(null); setCart([]) },
      isStaff: user?.roleName === 'Admin' || user?.roleName === 'Staff'
    }}>
      {children}
    </ShopContext.Provider>
  )
}

/** Loads data from the API and gives back { data, error, reload }. */
export function useLoad(path) {
  const [state, setState] = useState({})
  const reload = useCallback(() =>
    get(path).then(data => setState({ path, data })).catch(e => setState({ path, error: e.message })), [path])
  useEffect(() => { reload() }, [reload])
  return { ...(state.path === path ? state : {}), reload }
}

/** Runs an action, blocks double clicks and keeps the error message. */
export function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const run = async action => {
    setBusy(true)
    setError('')
    try { return await action() } catch (e) { setError(e.message) } finally { setBusy(false) }
  }
  return { busy, error, run }
}
