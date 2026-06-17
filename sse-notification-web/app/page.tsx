"use client";

import { useEffect, useRef, useState } from "react";

type NotificationDto = {
  notificationId: number;
  userId: string;
  title: string;
  message: string;
  type: string;
  isRead: boolean;
  createdUtcDate: string;
};

type ApiResponse<T> = {
  code: string;
  message: string;
  data: T;
  errors: string[];
};

const API_URL = process.env.NEXT_PUBLIC_API_URL ?? "http://localhost:5050";

export default function Home() {
  const [userId, setUserId] = useState("user-1");
  const [title, setTitle] = useState("Reservation Confirmed");
  const [message, setMessage] = useState("Your reservation has been confirmed.");
  const [notifications, setNotifications] = useState<NotificationDto[]>([]);
  const [connectionStatus, setConnectionStatus] = useState("Disconnected");
  const [isSending, setIsSending] = useState(false);

  const eventSourceRef = useRef<EventSource | null>(null);

  async function loadUnreadNotifications(currentUserId: string) {
    const response = await fetch(
      `${API_URL}/api/notifications/${currentUserId}/unread`,
      {
        cache: "no-store",
      }
    );

    const result = (await response.json()) as ApiResponse<NotificationDto[]>;

    if (result.code === "200") {
      setNotifications(result.data);
    }
  }

  function connectSse(currentUserId: string) {
    if (eventSourceRef.current) {
      eventSourceRef.current.close();
    }

    const eventSource = new EventSource(
      `${API_URL}/api/notifications/stream/${currentUserId}`
    );

    eventSourceRef.current = eventSource;

    setConnectionStatus("Connecting...");

    eventSource.onopen = () => {
      setConnectionStatus("Connected");
    };

    eventSource.addEventListener("notification", (event) => {
      const notification = JSON.parse(event.data) as NotificationDto;

      setNotifications((previous) => [notification, ...previous]);
    });

    eventSource.onerror = () => {
      setConnectionStatus("Disconnected / Reconnecting...");
    };
  }

  async function sendNotification() {
    setIsSending(true);

    try {
      const response = await fetch(`${API_URL}/api/notifications/send`, {
        method: "POST",
        headers: {
          "Content-Type": "application/json",
        },
        body: JSON.stringify({
          userId,
          title,
          message,
          type: "success",
        }),
      });

      const result = await response.json();

      if (result.code !== "200") {
        alert(result.message ?? "Failed to send notification.");
      }
    } finally {
      setIsSending(false);
    }
  }

  async function markAsRead(notificationId: number) {
    const response = await fetch(
      `${API_URL}/api/notifications/${notificationId}/read`,
      {
        method: "POST",
      }
    );

    const result = await response.json();

    if (result.code === "200") {
      setNotifications((previous) =>
        previous.map((item) =>
          item.notificationId === notificationId
            ? { ...item, isRead: true }
            : item
        )
      );
    }
  }

  useEffect(() => {
    loadUnreadNotifications(userId);
    connectSse(userId);

    return () => {
      eventSourceRef.current?.close();
    };
  }, [userId]);

  const unreadCount = notifications.filter((x) => !x.isRead).length;

  return (
    <main className="min-h-screen bg-gray-100 p-6">
      <div className="mx-auto max-w-3xl space-y-6">
        <section className="rounded-2xl bg-white p-6 shadow">
          <h1 className="text-2xl font-bold text-gray-900">
            SSE Notification Demo
          </h1>

          <p className="mt-2 text-sm text-gray-600">
            Backend: .NET API | Frontend: Next.js | Transport: Server-Sent Events
          </p>

          <div className="mt-4 rounded-lg bg-gray-50 p-3 text-sm">
            <p>
              Connection Status:{" "}
              <span className="font-semibold">{connectionStatus}</span>
            </p>
            <p>
              Current User: <span className="font-semibold">{userId}</span>
            </p>
            <p>
              Unread Count: <span className="font-semibold">{unreadCount}</span>
            </p>
          </div>
        </section>

        <section className="rounded-2xl bg-white p-6 shadow">
          <h2 className="text-lg font-semibold text-gray-900">
            Send Test Notification
          </h2>

          <div className="mt-4 space-y-4">
            <div>
              <label className="text-sm font-medium text-gray-700">
                User ID
              </label>
              <input
                value={userId}
                onChange={(e) => setUserId(e.target.value)}
                className="mt-1 w-full rounded-lg border border-gray-300 px-3 py-2 text-gray-900"
              />
            </div>

            <div>
              <label className="text-sm font-medium text-gray-700">
                Title
              </label>
              <input
                value={title}
                onChange={(e) => setTitle(e.target.value)}
                className="mt-1 w-full rounded-lg border border-gray-300 px-3 py-2 text-gray-900"
              />
            </div>

            <div>
              <label className="text-sm font-medium text-gray-700">
                Message
              </label>
              <textarea
                value={message}
                onChange={(e) => setMessage(e.target.value)}
                className="mt-1 w-full rounded-lg border border-gray-300 px-3 py-2 text-gray-900"
                rows={3}
              />
            </div>

            <button
              onClick={sendNotification}
              disabled={isSending}
              className="rounded-lg bg-black px-4 py-2 text-white disabled:opacity-50"
            >
              {isSending ? "Sending..." : "Send Notification"}
            </button>
          </div>
        </section>

        <section className="rounded-2xl bg-white p-6 shadow">
          <h2 className="text-lg font-semibold text-gray-900">
            Notifications
          </h2>

          <div className="mt-4 space-y-3">
            {notifications.length === 0 ? (
              <p className="text-sm text-gray-500">No notifications yet.</p>
            ) : (
              notifications.map((notification) => (
                <div
                  key={notification.notificationId}
                  className="rounded-xl border border-gray-200 p-4"
                >
                  <div className="flex items-start justify-between gap-3">
                    <div>
                      <p className="font-semibold text-gray-900">
                        {notification.title}
                      </p>
                      <p className="mt-1 text-sm text-gray-600">
                        {notification.message}
                      </p>
                      <p className="mt-2 text-xs text-gray-400">
                        {new Date(
                          notification.createdUtcDate
                        ).toLocaleString()}
                      </p>
                    </div>

                    <span
                      className={`rounded-full px-2 py-1 text-xs ${
                        notification.isRead
                          ? "bg-gray-100 text-gray-600"
                          : "bg-green-100 text-green-700"
                      }`}
                    >
                      {notification.isRead ? "Read" : "Unread"}
                    </span>
                  </div>

                  {!notification.isRead && (
                    <button
                      onClick={() => markAsRead(notification.notificationId)}
                      className="mt-3 rounded-lg border border-gray-300 px-3 py-1 text-sm text-gray-700"
                    >
                      Mark as read
                    </button>
                  )}
                </div>
              ))
            )}
          </div>
        </section>
      </div>
    </main>
  );
}