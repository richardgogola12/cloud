package sk.rgogola.cloud.ui

import android.app.Activity
import android.content.Intent
import android.os.Bundle

/** Prijme návrat zo spoločného prihlásenia (cloudapp://sso?code=…) a odovzdá kód prihlasovacej obrazovke. */
class SsoReturnActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val code = intent?.data?.getQueryParameter("code")
        if (code != null && Regex("^[a-f0-9]{64}$").matches(code)) {
            startActivity(Intent(this, LoginActivity::class.java)
                .putExtra(LoginActivity.EXTRA_SSO_CODE, code)
                .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_NEW_TASK))
        }
        finish()
    }
}
