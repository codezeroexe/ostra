package app.ostra.mobile.ui

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.Text
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.LiveRegionMode
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.liveRegion
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.ostra.core.AmountInput
import app.ostra.core.Entry
import app.ostra.core.Money
import app.ostra.mobile.data.Store
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AddExpenseSheet(store: Store, onDismiss: () -> Unit) {
    val state = rememberModalBottomSheetState(skipPartiallyExpanded = true)
    val scope = rememberCoroutineScope()
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = state,
        containerColor = Theme.colors.page,
        dragHandle = {
            Box(Modifier.padding(top = 6.dp).size(36.dp, 5.dp).clip(CircleShape).background(Theme.colors.muted.copy(alpha = 0.4f)))
        },
    ) {
        AddExpenseView(store, close = { scope.launch { state.hide() }.invokeOnCompletion { onDismiss() } })
    }
}

@Composable
private fun AddExpenseView(store: Store, close: () -> Unit) {
    var text by rememberSaveable { mutableStateOf("") }
    var account by rememberSaveable { mutableStateOf("") }
    var paidFrom by rememberSaveable { mutableStateOf("") }
    var mode by rememberSaveable { mutableStateOf<Entry.Mode?>(null) }
    var note by rememberSaveable { mutableStateOf("") }
    // A short "Saved" line after each save, so it's clear the amount went in (not only a vibration).
    var saved by remember { mutableStateOf<String?>(null) }
    val amountFocus = remember { FocusRequester() }
    val focus = LocalFocusManager.current
    val haptics = rememberHaptics()

    val accounts = store.snapshot?.expenseAccounts ?: emptyList()
    val sources = store.snapshot?.paidFromAccounts ?: emptyList()
    // Most used first, so the usual one is already picked.
    val chosenAccount = accounts.firstOrNull { it.code == account } ?: accounts.firstOrNull()
    val chosenSource = sources.firstOrNull { it.code == paidFrom } ?: sources.firstOrNull()
    val chosenMode = mode ?: if (chosenSource?.kind == "bank") Entry.Mode.UPI else Entry.Mode.CASH
    val paise = AmountInput(text).paise

    fun save() {
        store.addExpense(paise, chosenAccount, chosenSource, chosenMode, note.trim())
        haptics.success()
        saved = "Saved " + Money.format(paise) + (chosenAccount?.let { " for ${it.name}" } ?: "") + ". It goes to your computer at the next sync."
        text = ""
        note = ""
        amountFocus.requestFocus()
    }

    LaunchedEffect(Unit) { amountFocus.requestFocus() }
    LaunchedEffect(saved) {
        if (saved != null) {
            delay(3000)
            saved = null
        }
    }

    Column(Modifier.fillMaxWidth().imePadding().navigationBarsPadding()) {
        Box(Modifier.fillMaxWidth().height(44.dp).padding(horizontal = 16.dp)) {
            PlainButton("Close", close, Modifier.align(Alignment.CenterStart))
            Text("Add expense", style = Type.headline, modifier = Modifier.align(Alignment.Center))
        }
        Column(Modifier.weight(1f, fill = false).verticalScroll(rememberScrollState()).padding(horizontal = 16.dp)) {
            Field(
                value = text,
                onValueChange = { text = AmountInput(it).text },
                placeholder = "₹0",
                style = num(48, true).copy(textAlign = TextAlign.Center),
                keyboard = KeyboardOptions(keyboardType = KeyboardType.Decimal, imeAction = ImeAction.Next),
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(vertical = 18.dp)
                    .focusRequester(amountFocus)
                    .semantics { contentDescription = "Amount in rupees" },
            )
            Section(plain = false) {
                if (accounts.isEmpty()) {
                    ListRow { Caption("No accounts yet. The computer fills them in when you review the entry.") }
                } else {
                    PickerRow("Account", accounts, chosenAccount, { it.name }) { account = it.code }
                    RowDivider()
                    PickerRow("Paid from", sources, chosenSource, { it.name }) {
                        paidFrom = it.code
                        mode = null
                    }
                }
                RowDivider()
                ListRow(Modifier.semantics(mergeDescendants = false) { contentDescription = "Payment method" }) {
                    Segmented(Entry.Mode.entries, chosenMode, { it.label }, { mode = it })
                }
                RowDivider()
                ListRow {
                    Field(
                        value = note,
                        // The computer refuses entries over 64 KB.
                        onValueChange = { note = it.take(200) },
                        placeholder = "Note (optional)",
                        keyboard = KeyboardOptions(imeAction = ImeAction.Done),
                        actions = KeyboardActions(onDone = { focus.clearFocus() }),
                        modifier = Modifier.fillMaxWidth(),
                    )
                }
            }
        }
        saved?.let {
            Text(
                it,
                style = Type.footnote,
                color = Theme.colors.pos,
                textAlign = TextAlign.Center,
                modifier = Modifier
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp)
                    .padding(top = 8.dp)
                    .semantics { liveRegion = LiveRegionMode.Polite },
            )
        }
        ProminentButton(::save, Modifier.padding(horizontal = 16.dp, vertical = 8.dp), enabled = paise > 0) {
            Text("Save expense")
        }
    }
}
