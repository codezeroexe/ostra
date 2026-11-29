package app.ostra.core

import kotlinx.serialization.json.Json

/** Unknown keys are ignored, as Swift's decoder does; defaults are always written. */
val OstraJson = Json {
    ignoreUnknownKeys = true
    encodeDefaults = true
    explicitNulls = false
}
