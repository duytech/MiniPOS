import { CurrencyPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, Signal, computed, inject, input } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { EMPTY, Observable, Subject, catchError, concatMap, defer, map, merge, of, scan, startWith, switchMap } from 'rxjs';

import { Order, OrderMenuItem, getStatusClass } from '../order.models';
import { OrderSplitSection } from '../order-split/order-split';
import { OrdersApi } from '../orders-api';
import { GENERIC_ERROR, getErrorMessage, isConflict, isNotFound } from '../api-error';

export const CHANGED_MESSAGE = 'The order changed. Showing the latest version.';

/** What the cashier asked for. The quantity to send is worked out when the write runs, from the latest order. */
type ItemWrite = { kind: 'remove'; itemId: string } | { kind: 'step'; itemId: string; step: 1 | -1 };

interface DetailState {
  order: Order | null;
  isLoading: boolean;
  isNotFound: boolean;
  error: string | null;
}

const INITIAL_STATE: DetailState = { order: null, isLoading: true, isNotFound: false, error: null };

type Patch = Partial<DetailState>;

@Component({
  selector: 'app-order-detail',
  imports: [CurrencyPipe, RouterLink, OrderSplitSection],
  templateUrl: './order-detail.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class OrderDetail {
  private readonly api = inject(OrdersApi);

  /** The `:id` route parameter (bound with `withComponentInputBinding`). */
  readonly id = input.required<string>();

  private readonly writes = new Subject<ItemWrite>();
  private readonly reloads = new Subject<void>();

  private readonly jobs$ = merge(this.writes, this.reloads.pipe(map(() => 'reload' as const)));

  /**
   * One pipeline for the screen. Loading uses switchMap: a new id makes the previous load useless.
   *
   * Writes use concatMap: every click counts and runs in order, one request at a time. Each write reads the order
   * the previous one returned, so three quick clicks on + send quantity 3, 4, 5 and add 3. exhaustMap would drop
   * clicks and switchMap would only cancel the request on the client, not on the server.
   *
   * Reloads (the split section saw a conflict) queue in the same concatMap: a reload read before a write committed
   * must not land after it and put the older quantity back on screen, or the next + would send a stale quantity.
   */
  private readonly state$ = toObservable(this.id).pipe(
    switchMap((id) =>
      merge(
        this.load(id),
        this.jobs$.pipe(concatMap((job) => (job === 'reload' ? this.reload(id) : this.runWrite(id, job)))),
      ),
    ),
    scan((state: DetailState, patch: Patch) => ({ ...state, ...patch }), INITIAL_STATE),
  );

  protected readonly state: Signal<DetailState> = toSignal(this.state$, { initialValue: INITIAL_STATE });

  protected readonly order = computed(() => this.state().order);
  protected readonly isOpen = computed(() => this.order()?.status === 'Open');
  protected readonly getStatusClass = getStatusClass;

  protected removeItem(item: OrderMenuItem): void {
    this.writes.next({ kind: 'remove', itemId: item.id });
  }

  protected increase(item: OrderMenuItem): void {
    this.writes.next({ kind: 'step', itemId: item.id, step: 1 });
  }

  protected decrease(item: OrderMenuItem): void {
    this.writes.next({ kind: 'step', itemId: item.id, step: -1 });
  }

  /** The split section saw a conflict (or its split vanished): show the latest order and say why. */
  protected handleSplitChanged(): void {
    this.reloads.next();
  }

  private load(id: string): Observable<Patch> {
    return this.api.get(id).pipe(
      map((order): Patch => ({ order, isLoading: false })),
      catchError((error: unknown) =>
        of<Patch>(isNotFound(error) ? { isLoading: false, isNotFound: true } : { isLoading: false, error: GENERIC_ERROR }),
      ),
      // A different order: start from an empty screen, not the previous order's items.
      startWith<Patch>(INITIAL_STATE),
    );
  }

  private reload(id: string): Observable<Patch> {
    return this.api.get(id).pipe(
      map((order): Patch => ({ order, isLoading: false, error: CHANGED_MESSAGE })),
      catchError(() => of<Patch>({ isLoading: false, error: GENERIC_ERROR })),
      startWith<Patch>({ isLoading: true }), // keeps `order`: the previous data stays on screen
    );
  }

  private runWrite(id: string, write: ItemWrite): Observable<Patch> {
    return defer(() => {
      // The latest order on screen: the one the previous write (or reload) returned.
      const order = this.state().order;
      const item = order?.items.find((l) => l.id === write.itemId);
      const canWrite = order?.status === 'Open' && item !== undefined;
      if (!canWrite) {
        return EMPTY; // the item is already gone (e.g. a second click on Remove) or the order is read-only
      }

      let request: Observable<Order>;
      if (write.kind === 'remove') {
        request = this.api.removeItem(id, item.id);
      } else {
        const quantity = item.quantity + write.step;
        if (quantity < 1) {
          return EMPTY; // − stops at 1; removing an item is only done with Remove
        }
        request = this.api.changeItemQuantity(id, item.id, quantity);
      }

      return request.pipe(
        map((updated): Patch => ({ order: updated, isLoading: false, error: null })),
        catchError((error: unknown) => this.handleWriteError(id, error)),
        startWith<Patch>({ isLoading: true }), // keeps `order`: the previous data stays on screen
      );
    });
  }

  private handleWriteError(id: string, error: unknown): Observable<Patch> {
    const isOrderChanged = isConflict(error) || isNotFound(error);
    if (isOrderChanged) {
      // Someone else changed the order (or removed the item): show the latest version.
      return this.reload(id);
    }
    return of<Patch>({ isLoading: false, error: getErrorMessage(error) });
  }
}
