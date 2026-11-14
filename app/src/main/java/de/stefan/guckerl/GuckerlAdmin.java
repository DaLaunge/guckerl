// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) DaLaunge
package de.stefan.guckerl;

import android.app.admin.DeviceAdminReceiver;

/**
 * Device admin receiver. It only exists so that Guckerl can be set as device owner of a dedicated webcam phone
 * ({@code adb shell dpm set-device-owner de.stefan.guckerl/.GuckerlAdmin}). Without that, the app runs as usual.
 */
public class GuckerlAdmin extends DeviceAdminReceiver {
}
