package app.ostra.mobile.data

import androidx.room.Dao
import androidx.room.Database
import androidx.room.Entity
import androidx.room.Insert
import androidx.room.OnConflictStrategy
import androidx.room.PrimaryKey
import androidx.room.Query
import androidx.room.RoomDatabase
import kotlinx.coroutines.flow.Flow

/** An entry saved on the phone, kept until the computer confirms it. */
@Entity(tableName = "outbox")
class OutboxItem(
    @PrimaryKey val uuid: String,
    val json: ByteArray,
    /** Epoch milliseconds. */
    val createdAt: Long,
    val title: String,
    val amountPaise: Long,
    /** waiting, sent or rejected */
    val state: String = "waiting",
    val reason: String? = null,
    val number: String? = null,
)

@Dao
interface OutboxDao {
    @Query("SELECT * FROM outbox ORDER BY createdAt DESC")
    fun newestFirst(): Flow<List<OutboxItem>>

    @Query("SELECT * FROM outbox WHERE state = 'waiting' ORDER BY createdAt")
    suspend fun waiting(): List<OutboxItem>

    @Insert(onConflict = OnConflictStrategy.IGNORE)
    suspend fun insert(item: OutboxItem)

    @Query("UPDATE outbox SET state = :state, reason = :reason WHERE uuid = :uuid")
    suspend fun mark(uuid: String, state: String, reason: String?)

    @Query("UPDATE outbox SET number = :number WHERE uuid = :uuid")
    suspend fun setNumber(uuid: String, number: String?)
}

@Database(entities = [OutboxItem::class], version = 1, exportSchema = false)
abstract class OstraDatabase : RoomDatabase() {
    abstract fun outbox(): OutboxDao
}
