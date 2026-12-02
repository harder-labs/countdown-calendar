<script setup lang="ts">
import PublicNav from "../components/PublicNav.vue"
import DemoAnimation from "../components/DemoAnimation.vue"
</script>
<template>
  <PublicNav />
  <section class="brochure-hero">
    <div class="brochure-copy">
      <p class="eyebrow">Open source · Made for families</p>
      <h1>A little joy.<br/><em>Every day.</em></h1>
      <p class="brochure-lead">Create a personal countdown for the people you love. A message, a memory, a riddle, or a surprise behind every door.</p>
      <div class="brochure-actions">
        <RouterLink class="brochure-cta" to="/demo">Try the live demo <span aria-hidden="true">→</span></RouterLink>
        <a class="brochure-link" href="https://github.com/harder-labs/daydropcal">Explore on GitHub ↗</a>
      </div>
      <p class="brochure-note">No sign-up needed to explore the fictional demo.</p>
    </div>
    <div class="brochure-illustration">
      <img src="/wooden-advent-calendar.webp" alt="A traditional wooden German-style Advent house with twenty-four little decorated doors" width="900" height="900"/>
    </div>
  </section>
  <section class="brochure-features" aria-label="What you can make">
    <article><span aria-hidden="true">✦</span><h2>Make it personal</h2><p>Mix notes, photos, videos, songs, quizzes, polls, riddles and gifts in any order.</p></article>
    <article><span aria-hidden="true">◇</span><h2>Share it privately</h2><p>Invite family members and unlock surprises on the right day in their own time zone.</p></article>
    <article><span aria-hidden="true">✳</span><h2>Take it with you</h2><p>Install it on iPhone, iPad or Android. Revisit opened doors throughout the season.</p></article>
  </section>
  <section class="brochure-showcase">
    <p class="eyebrow">See it in action</p>
    <h2>A calendar that feels like opening a gift.</h2>
    <p>Each day brings a little surprise: photos, memories, questions, gifts and more. Explore the first twelve days in the public demo.</p>
    <DemoAnimation still="/guide-assets/calendar-tour.webp" animation="/guide-assets/calendar-tour.gif" alt="Fictional calendar walkthrough: opening a door, browsing a slideshow and answering a poll" caption="A quick look at the recipient experience." />
    <h2>Make every door your own.</h2>
    <p>The private Calendar studio lets you build, preview and publish personalized surprises. Start with just a few days and add more over time.</p>
    <DemoAnimation still="/guide-assets/admin-tour.webp" animation="/guide-assets/admin-tour.gif" alt="Fictional admin walkthrough: creating a recipient and building a door with a question and gated photo" caption="A quick look at authoring in the studio." />
    <div class="guide-cards">
      <RouterLink to="/setup"><strong>Set up an instance →</strong><span>Hosting, storage, your domain and email.</span></RouterLink>
      <RouterLink to="/create-calendar"><strong>Create a calendar →</strong><span>Add recipients, build and publish doors.</span></RouterLink>
      <RouterLink to="/content-types"><strong>Explore content types →</strong><span>Twelve ways to surprise someone, with examples.</span></RouterLink>
    </div>
  </section>
  <section class="brochure-about">
    <p class="eyebrow">Built to be shared</p>
    <h2>Open source, from the heart.</h2>
    <p>DayDropCal is an open-source project for making meaningful countdown calendars. The live demo is fictional; the software can also be self-hosted for your own private calendar.</p>
    <a href="https://github.com/harder-labs/daydropcal">View the source and setup instructions ↗</a>
  </section>
</template>
