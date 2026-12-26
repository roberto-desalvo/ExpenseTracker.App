import { Injectable, computed, inject, signal } from "@angular/core";
import { ImportApi } from "../api/import.api";
import { NotificationService } from "../api/notification.service";
import Account from "../models/Account";
import { ImportLog, isImportActive } from "../models/ImportLog";
import { OneDriveConnection } from "../models/OneDriveConnection";
import { AccountsStore } from "./accounts.store";
import { AccountTypesStore } from "./account-types.store";
import { CurrentUserStore } from "./current-user.store";
import { OneDriveStore } from "./onedrive.store";
import { TransactionsStore } from "./transactions.store";

/** Intervallo di aggiornamento mentre ci sono import in coda o in elaborazione. */
export const IMPORT_POLL_INTERVAL_MS = 4000;

/** Attesa massima della fine di una sincronizzazione OneDrive avviata con Aggiorna (elaborata in coda). */
export const IMPORT_SYNC_TIMEOUT_MS = 5 * 60 * 1000;

/** Sincronizzazione OneDrive avviata con Aggiorna, di cui si attende la fine. */
interface SyncWatch {
  previous: OneDriveConnection;
  deadline: number;
  /** id dell'ultimo import già presente: i successivi sono nuovi, anche se si concludono tra due controlli */
  lastKnownId: number;
  /** nuovi import di cui è già stato notificato l'esito */
  reported: Set<number>;
}

/**
 * Import da file: conti importabili dell'utente, caricamento asincrono e storico (ImportLogs).
 * Finché ci sono import in corso lo store li ricontrolla periodicamente (anche fuori dalla pagina Import, per quelli
 * caricati in questa sessione): quando uno si conclude notifica l'esito e, se ha importato movimenti, aggiorna le viste.
 */
@Injectable({ providedIn: "root" })
export class ImportsStore {
  private readonly api = inject(ImportApi);
  private readonly accounts = inject(AccountsStore);
  private readonly accountTypes = inject(AccountTypesStore);
  private readonly currentUser = inject(CurrentUserStore);
  private readonly transactions = inject(TransactionsStore);
  private readonly notifications = inject(NotificationService);
  private readonly oneDrive = inject(OneDriveStore);

  /** Conti dell'utente di un tipo importabile; l'utente demo non può importare file. */
  readonly importableAccounts = computed<Account[]>(() => {
    if (this.currentUser.isDemo()) return [];
    const types = this.accountTypes.byId();
    return this.accounts.all().filter((a) => a.accountTypeId != null && types.get(a.accountTypeId)?.supportsImport === true);
  });
  readonly canImport = computed(() => this.importableAccounts().length > 0);

  readonly logs = signal<ImportLog[]>([]);
  readonly totalCount = signal(0);
  readonly page = signal(0);
  readonly pageSize = signal(20);
  readonly isLoading = signal(false);
  readonly activeCount = computed(() => this.logs().filter(isImportActive).length);

  /** aggiornamento manuale in avvio (lettura dello storico e richiesta di sincronizzazione) */
  readonly isRefreshing = signal(false);
  /** true mentre si attende la fine della sincronizzazione OneDrive avviata con Aggiorna */
  readonly isSyncing = signal(false);

  private syncWatch: SyncWatch | null = null;
  private pageActive = false;
  /** import visti in coda/in elaborazione, di cui notificare l'esito */
  private readonly pending = new Map<number, ImportLog>();
  private timer: ReturnType<typeof setTimeout> | null = null;
  private requestId = 0;

  /** Chiamata dalla pagina Import all'apertura; restituisce la funzione di disattivazione. */
  activate(): () => void {
    this.pageActive = true;
    void this.load(true);
    return () => {
      this.pageActive = false;
      if (!this.shouldPoll()) this.stopPolling();
    };
  }

  modifyPage(page: number) {
    this.page.set(page);
    void this.load(true);
  }

  modifyPageSize(pageSize: number) {
    this.pageSize.set(pageSize);
    this.page.set(0);
    void this.load(true);
  }

  /**
   * Rilegge lo storico e, se OneDrive è collegato, avvia l'import dei file ancora presenti nelle cartelle banca;
   * fino alla fine della sincronizzazione lo storico si aggiorna da solo.
   */
  async refresh() {
    if (this.isRefreshing()) return;
    this.isRefreshing.set(true);
    try {
      this.page.set(0);
      const loaded = await this.load(false);
      if (!loaded || this.syncWatch) return;

      const lastKnownId = Math.max(0, ...this.logs().map((l) => l.id));
      const previous = await this.oneDrive.syncIfConnected();
      if (!previous) return;

      this.syncWatch = { previous, lastKnownId, deadline: Date.now() + IMPORT_SYNC_TIMEOUT_MS, reported: new Set() };
      this.isSyncing.set(true);
      this.schedulePoll();
    } finally {
      this.isRefreshing.set(false);
    }
  }

  /** Carica il file e lo mette in coda; l'esito arriva poi con il polling. */
  async upload(accountId: number, file: File): Promise<ImportLog> {
    const log = await this.api.upload(accountId, file);
    this.pending.set(log.id, log);
    if (this.pageActive) {
      this.page.set(0);
      await this.load(false);
    } else {
      this.schedulePoll();
    }
    return log;
  }

  private async poll() {
    const watch = this.syncWatch;
    // prima lo stato della sincronizzazione, poi lo storico: così l'ultima lettura contiene tutti gli esiti
    const finished = watch !== null && (Date.now() >= watch.deadline || (await this.oneDrive.hasSyncedSince(watch.previous)));
    const loaded = await this.load(false);
    if (finished && loaded) this.endSync();
  }

  private endSync() {
    this.syncWatch = null;
    this.isSyncing.set(false);
    if (!this.shouldPoll()) this.stopPolling();
  }

  /** Restituisce true se lo storico è stato aggiornato (false in caso di errore o se superata da una lettura successiva). */
  private async load(showLoading: boolean): Promise<boolean> {
    this.stopPolling();
    const id = ++this.requestId;
    if (showLoading) this.isLoading.set(true);
    try {
      const result = await this.api.query({ page: this.pageActive ? this.page() : 0, pageSize: this.pageSize() });
      if (id !== this.requestId) return false;
      if (this.pageActive) {
        this.logs.set(result.items);
        this.totalCount.set(result.totalCount);
      }
      this.track(result.items);
      this.schedulePoll();
      return true;
    } catch {
      // errore mostrato dal layer API: il polling si ferma e riparte alla prossima apertura della pagina
      if (id === this.requestId) this.endSync();
      return false;
    } finally {
      if (id === this.requestId && showLoading) this.isLoading.set(false);
    }
  }

  private track(items: ImportLog[]) {
    let importedTransactions = false;
    for (const item of items) {
      if (isImportActive(item)) {
        this.pending.set(item.id, item);
        continue;
      }
      const watch = this.syncWatch;
      const isNew = watch !== null && item.id > watch.lastKnownId && !watch.reported.has(item.id);
      if (!this.pending.delete(item.id) && !isNew) continue;
      watch?.reported.add(item.id);

      const file = item.fileName ? `“${item.fileName}”` : "del file";
      if (item.status === "Completed") {
        importedTransactions ||= item.newTransactionsCount > 0;
        this.notifications.showSuccess(`Import ${file} completato: ${item.newTransactionsCount} nuovi movimenti`);
      } else {
        this.notifications.showError(`Import ${file} non riuscito${item.errorMessage ? `: ${item.errorMessage}` : ""}`);
      }
    }
    if (importedTransactions) this.transactions.notifyExternalChange();
  }

  private shouldPoll() {
    return this.pending.size > 0 || this.syncWatch !== null;
  }

  private schedulePoll() {
    this.stopPolling();
    if (!this.shouldPoll()) return;
    this.timer = setTimeout(() => void this.poll(), IMPORT_POLL_INTERVAL_MS);
  }

  private stopPolling() {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }
}
